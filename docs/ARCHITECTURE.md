# How TinyHands works

TinyHands looks simple: it draws a hand where the mouse is. The work goes into two promises:

1. **The pointer never lags.** The hand follows the mouse at the monitor's refresh rate, even at 4K.
2. **The mouse is never taken hostage.** TinyHands swallows clicks while the pointer is on. If it hangs or
   crashes, the user must get their mouse and cursor back without having to log off.

Most of the design follows from those two promises.

## The pieces

| Folder | What lives there |
|---|---|
| `App/` | Startup, the tray icon and menu, the toolbar, hotkeys, settings and their window, commands, the watchdog |
| `Input/` | The low-level mouse and keyboard hooks, the decision about which clicks to swallow, finding Windows' open pop-ups, hiding the cursor |
| `Pointer/` | What the pointer *is*: the hand pictures, the bamboo cane, the arm's geometry, how it moves (`PointerController`), ink (line and highlighter) and its colours, and every look-and-feel number (`Tuning.cs`) |
| `Rendering/` | Drawing it: the render thread, one see-through window per monitor, the painter, and `Overlay`, which ties them together |
| `Interop/` | `Win32.cs`: small helpers. The Windows API declarations themselves are generated at build time by [CsWin32](https://github.com/microsoft/CsWin32) from the names in `src/TinyHands/NativeMethods.txt` |

All of these are in `src/TinyHands`. `src/TinyHandsHelper` is a second, tiny program that restores the cursor if TinyHands is killed.

The classes with real logic (`ClickRouter`, `ShiftTapDetector`, `PointerController`, `ArmGeometry`, `Ink`,
`Command`, `Watchdog.Check`, `Settings`) are plain C# with no windows or hooks, and the tests cover them.
The classes that talk to Windows are kept thin around them.

## Three threads

```mermaid
flowchart LR
    subgraph UI["UI thread (TrayApp)"]
        tray[Tray icon & menu]
        bar[Toolbar]
        hot[Hotkeys]
        pipe[[Command pipe<br/>background thread]]
    end
    subgraph HOOK["Hook thread (InputHook)"]
        ll[Low-level mouse &<br/>keyboard hooks]
        router[ClickRouter]
    end
    subgraph RENDER["Render thread (Overlay)"]
        ctl[PointerController]
        paint[PointerPainter]
        surf[One layered window<br/>per monitor]
    end
    wd([Watchdog timer])

    ll --> router
    router -- "events queue + wake" --> ctl
    UI -- "Post(work)" --> RENDER
    RENDER -- "events via SynchronizationContext" --> UI
    pipe -- BeginInvoke --> UI
    wd -. "heartbeats" .-> UI
    wd -. "heartbeats" .-> RENDER
    wd -- "Failsafe()" --> HOOK
```

**UI thread.** An ordinary WinForms thread running `TrayApp`. It owns the tray icon, the toolbar, the settings and help windows and the
hotkeys, and it handles commands. It never draws the pointer.

**Hook thread.** Created by `InputHook`, and it does nothing but run the low-level hooks. Windows calls a
low-level hook on the thread that installed it, and holds back *every* mouse event in the session until the
callback returns. If that thread were busy, the whole desktop's pointer would stutter, and after a few slow
calls Windows quietly removes the hook. So the callback only asks `ClickRouter` whether to swallow the event,
puts it on a queue, and wakes the render thread.

**Render thread.** Created by `RenderThread` and driven by `Overlay`. Each frame it reads the cursor
position, drains the input queue into `PointerController`, works out the arm's pose, draws into the window
for the cursor's monitor, and presents. It paces itself with `DwmFlush`, which returns once per screen
refresh. When the pointer is still, it checks only ten times a second
(`Tuning.IdleTickMs`) until something wakes it. When the pointer is off, it does no work at all.

The threads talk in three ways, so that none of them touches another's windows or drawing state:

- **UI → render:** `Overlay.Post(action)` queues work that runs on the render thread. The public `Overlay`
  methods that change the pointer (`Activate`, `SetStyle`, `Clear`…) are each a `Post`.
- **Render → UI:** `Overlay`'s events (`ActiveChanged`, `MonitorChanged`, `StyleChanged`…) are raised
  through the UI thread's `SynchronizationContext`, so handlers in `TrayApp` run on the UI thread.
- **Hook → render:** a `ConcurrentQueue<InputEvent>` and an `AutoResetEvent` to wake the render thread.

They do share the settings. Only the UI thread changes `Settings.Current`; the render thread reads single values from it
whenever it needs them. `Overlay` reads them and passes them on, so `Ink`, `PointerPainter`, `ArmGeometry` and `InputHook`
show what they depend on. Don't add a setting there that is only right together with another one, and never change a
list in the settings that the render thread reads: replace it.

`PointerStyles`, `InkColors` and `LineThicknesses` list what there is to choose from; `Settings` knows what the user chose
(`ChosenPointer`, `PinnedPointers`, `ChosenInk`, `ChosenThickness`).

`Overlay` has a `[Conditional("DEBUG")]` assert that its state is only touched on the render thread.

## How a click becomes a tap

When the pointer is on, a click must not reach the app underneath (the hand *taps*, it doesn't click). But
Windows apps get confused if they see a button release without its press, or a press without its release.
So `ClickRouter` decides at **press** time and remembers: the release of that button always gets the same
treatment as its press. Some cases let the click through:

- **Alt held, or click-through on (double-tap Shift).** The click goes through, and the hand still presses. With click-through on,
  Alt does the opposite: the press is swallowed and draws. `ClickRouter.GoesThrough` decides. The "Use the hand as the mouse" option
  is click-through that is on from the start.
- **Over the toolbar, the settings and help windows, the taskbar, or an open Windows pop-up** (Search, Start, notifications, quick settings).
  The click goes through untouched, and the normal cursor shows there. Windows keeps its pop-ups in a layer
  above every app window, so the hand can't be drawn over them; `SystemPopups` finds them by that layer.
  The pop-up behind the taskbar's ^ arrow isn't in it, so that one is found by name. `PassThroughAreas` keeps the list of all these places.
- **One of TinyHands' own menus or drop-down lists is open.** Everything goes through, so it works.

A swallowed press goes to `PointerController`. If it is released within `Tuning.TapSlop` pixels of where
it started, it is a tap: the hand presses and springs back, and the tap sound plays. If it moves further, it
becomes a stroke of ink starting at the press point: a freehand line for the left button, a rectangle for the right one.

The stroke is drawn with an `InkPen`: a solid line in the chosen colour (`InkColors`) and thickness (`LineThicknesses`), or the
highlighter if that setting is on. Holding Ctrl adds an arrowhead to a line but not to a rectangle, and holding Shift swaps to the other pen. `Overlay` reads both keys every frame and
passes the pen to `Ink.SetPen`, which restyles the whole stroke, so they can change partway through. Shift presses
while drawing never count towards the double tap (`ShiftTapDetector`). `Ink` draws a highlighter stroke as one
see-through path, so it doesn't get darker where it crosses itself.

A tap sound can be as short as 16 ms, and a sound output that has gone to sleep takes longer than that to wake up. So
while the pointer is on and makes sounds, `SoundOutput` keeps the output awake by playing something too faint to hear. It stops once the mouse
has been still for `Tuning.SoundSleepsAfterMs`, because Windows doesn't let a PC go to sleep while a sound plays.

## Hiding the system cursor

The hand replaces the cursor, so the real cursor has to disappear. `ShowCursor(false)` doesn't work: it
only hides the cursor over your own windows, and TinyHands' windows let clicks through, so the cursor is
always over someone else's. Instead `CursorHider` uses `SetSystemCursor` to swap every system cursor for a
blank one. That changes the cursor for the whole session, so it must be undone in every case:

| When | Done by |
|---|---|
| Pointer turned off | `Overlay` calls `CursorHider.Show()` |
| Pointer over TinyHands' own windows, the taskbar or a Windows pop-up | Shown temporarily, hidden again when it leaves |
| Quit | `TrayApp.Quit` |
| Unhandled exception, process exit | Handlers installed in `Program`. An error on the UI thread doesn't end TinyHands, so it also turns the pointer off |
| A hang | The watchdog (below) |
| TinyHands is killed, for example in Task Manager, or a crash that nothing could catch | `TinyHandsHelper.exe`, a program of its own that waits for TinyHands to end and then restores the cursor in the same way. `CursorGuard` starts it when the pointer is first turned on |
| The helper was killed too | The next start calls `CursorHider.Restore()` first |

`Restore()` reloads the user's cursor scheme (`SPI_SETCURSORS`). That is always safe, even if nothing was
hidden.

## The see-through windows

Each monitor the pointer visits gets its own window (`Surface` in `MonitorSurfaces.cs`). It is:

- **layered** (`WS_EX_LAYERED`): its pixels come from a bitmap with per-pixel transparency;
- **transparent to clicks** (`WS_EX_TRANSPARENT`): the mouse goes to whatever is underneath;
- **topmost, a tool window, never activated**: above other windows, not on the taskbar or in Alt+Tab, and
  it never takes the keyboard focus.

The painter draws into a DIB section (a bitmap TinyHands can write to directly), and
`UpdateLayeredWindowIndirect` hands Windows only the rectangle that changed: the hand's old and new
positions. That is why a frame typically takes under a millisecond at 1080p and
about three at 4K. (`TinyHands.exe --bench` in a Debug build measures it.)

There is one window per monitor, not one spanning the whole desktop, because monitors can have different
DPIs and arrangements (PowerToys FancyZones, different scaling). Within its monitor a window is simple:
one pixel grid, one scale. The hand's size comes from the main monitor (`ArmGeometry.SizeBase`), so it looks the
same on every screen. Ink belongs to the monitor it was drawn on and fades there when the
pointer moves on.

Undo works across the monitors. `Overlay` takes away the newest line on any of them, or, when there are no lines left, brings
back the ones that were last cleared, opening a monitor's window again if it had gone. Turning the pointer off forgets them.

## Sharing one window

A video call that shares a single window captures only that window, so the see-through windows above are missing. `SharedView`
("TinyHands view") is a window to share instead. It holds DWM thumbnails, the live copies that the taskbar's previews use:
one of the app's window, and one of each see-through window on top. Windows keeps them up to date, so TinyHands never
reads what is in the app's window.

A window that is hidden or minimized can't be captured, so `SharedView` stays exactly behind the real one, and next to the
screens while that is minimized. A timer follows the real window about 30 times a second.

The toolbar's share button shares the window in front. `OpenWindows.Choose` decides which that is: one on the toolbar's monitor
comes before the active window elsewhere, because while clicks are taps, pointing at a window doesn't make it active.

## The watchdog

While the pointer is on, every click passes through TinyHands. If the render thread or the UI thread hangs,
clicks stop working. `Watchdog` runs on a thread-pool timer, separate from both threads. Twice a second
it reads their heartbeats, and if either is stuck (`RenderStallMs`, `UiStallMs`) it calls
`Overlay.Failsafe`. That function needs neither stuck thread: it tells the hook thread to remove the hooks
and restores the cursor itself. A balloon then explains what happened. Debug builds have
`debug-hang-render` and `debug-hang-ui` commands so you can watch it work.

## One instance, and tinyhands:// links

`SingleInstance` holds a mutex, so only one copy of TinyHands runs per session, whether it came from the zip, the
[setup program](#the-setup-program) or a [Windows package](#running-as-a-windows-package). Version 1.0.0, then called
TinyHand, counts too. A second launch (another `TinyHands.exe`, a `tinyhands://on` link, a script) sends its command
over a named pipe to the one already running, and exits. The pipe:

- accepts only connections from the same Windows account (`PipeOptions.CurrentUserOnly`);
- reads one line of at most `Command.MaxLength` characters;
- passes it to `Command.Parse`, which recognises a fixed list of commands and ignores everything else.

`UrlScheme` registers `tinyhands://` under HKCU, so it needs no admin rights.

## Files TinyHands writes

All of them are in `%APPDATA%\TinyHands` (a [Windows package](#running-as-a-windows-package) has its own folder):

- `settings.json`: the user's choices. Numbers are clamped to a sensible range when read, and if the file
  doesn't parse, the defaults are used instead, so a hand-edited file can't break anything. The unreadable file is kept as
  `settings.damaged.json`. Each save writes `settings.json.new` first and then swaps it in, so a crash can't cut the file short.
- `state.json`: what TinyHands is doing right now, for scripts. Removed on quit.
- `tinyhands.log`: events and errors, for troubleshooting. It never records keys or what is on the screen.
- `hands\`: the user's own hand pictures, which the user puts there (TinyHands only creates the folder). They are size-checked before they are decoded.

## The setup program

`packaging/setup/TinyHands.iss` installs the same files as the zip in `%LOCALAPPDATA%\Programs\TinyHands`, for the current user, so
it needs no admin rights. ARM PCs have their own setup program, from the same script and with the same ID, so either one
can upgrade the other. The app doesn't know or care that it was installed. Besides copying files and adding a Start
menu entry, the script:

- **closes the running copy** before it installs or uninstalls, by sending `quit` over the same pipe that later launches
  use. It works for any copy, so a new install never hands over to an old one. The mutex and pipe names must match
  `SingleInstance.cs`;
- **starts it again after a silent update**, such as one by a package manager, if it was running. Otherwise the last page of
  setup offers to start it;
- **moves "Start with Windows"** to the installed copy if it was on for a copy from the zip;
- **removes the links and "Start with Windows"** when uninstalling, if they point at the installed copy. Settings and custom
  hands stay.

## Running as a Windows package

`scripts/build-package.ps1` can also build TinyHands as an MSIX, the format the Microsoft Store uses. The program is the
same; `AppPackage` notices that it was installed that way, and three things change:

- **Links and starting with Windows** come from `packaging/msix/AppxManifest.xml`, not the registry. The menu's
  **Start with Windows…** opens Windows Settings, where the user turns it on.
- **Files** go in `%LOCALAPPDATA%\Packages\<package>\LocalState`. Windows redirects what a package writes to
  `%APPDATA%`, so File Explorer and scripts would look in the wrong place. Uninstalling deletes this folder.
- **`TinyHands.exe`** works as a command in any terminal, through an alias in the manifest.

## Where to start

- **Change how the pointer looks or moves:** `Pointer/Tuning.cs` holds every number, each with a comment.
- **Change what a click does:** `Input/ClickRouter.cs` and `Pointer/PointerController.cs`. Both have
  tests that describe the current behaviour.
- **Add a command:** `App/Command.cs` (parsing, with tests), then `TrayApp.Handle`.
- **Add a menu item:** `App/TrayMenu.cs`.
- **Add a toolbar button:** the list in the constructor of `App/Toolbar.cs`.
- **Add an on/off option:** a property in `App/Settings.cs`, then a line in `App/Options.cs`. The menu and the settings window pick it up.
- **Add any other setting:** a property in `App/Settings.cs`, then a row in the constructor of `App/SettingsWindow.cs`.
- **Add a line colour:** `Pointer/InkColors.cs`. The toolbar, the menu and the settings window pick it up.
- **Add a line thickness:** `Pointer/LineThicknesses.cs`. The menu and the settings window pick it up.
- **Add a built-in hand:** `Pointer/PointerStyles.cs`. `HandMeasurer` finds the fingertip and the
  stick by itself.
