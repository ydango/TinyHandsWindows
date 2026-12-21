# TinyHand for Windows

A tiny hand on a stick that points at things on your Windows 11 screen. It is a Windows port of
[TinyHand for macOS](https://github.com/nilbuild/tinyhand), made for screen shares, demos and recordings.

## Build and run

Requires the .NET 10 SDK.

```powershell
.\fetch-assets.ps1        # optional: the 36 hand designs and 15 tap sounds from the original (~65 MB, MIT)
dotnet build -c Release
.\bin\Release\net10.0-windows\TinyHand.exe
```

If you skip `fetch-assets.ps1`, you still get a built-in drawn "Classic" hand, the laser dot and a synthesized tap sound.

To publish a single self-contained folder that runs without .NET installed:

```powershell
dotnet publish -c Release -r win-x64 --self-contained -o publish
```

## Use

| | |
|---|---|
| Click the tray icon, or **Ctrl+Alt+H** | Turn the pointer on or off |
| Right-click the tray icon | Menu: pointer, sound, size, fade time, options |
| Click | Tap (nothing underneath gets clicked) |
| Hold and drag | Draw on the screen |
| Hold **Ctrl** while drawing | Add an arrowhead to the end of the line |
| Hold **Alt** while clicking | Click for real |
| Double-tap **Shift** | Let every click through until you double-tap again |
| **Ctrl+Alt+X** | Clear the drawing |
| **Esc** | Clear everything and turn the pointer off |

While the pointer is on, a toolbar at the bottom of the screen lets you pick a hand or the laser dot, mute the
tap sound, or exit. Clicks on the toolbar and the taskbar always go through.

The pointer turns off when you lock the PC or it goes to sleep.

### Multiple monitors

- The hand, the toolbar and the drawing follow the mouse to whichever monitor it is on.
- A drawing stays on the monitor where you made it, and keeps fading there, while you point somewhere else.
  **Ctrl+Alt+X** and **Esc** clear every monitor.
- The hand is sized from each monitor's shorter side, so it looks the same on portrait and landscape screens.
- If you add, remove or rearrange monitors, TinyHand picks up the new layout.
- PowerToys FancyZones needs no setup. TinyHand's windows are tool windows, which FancyZones never snaps.
  While the pointer is on, a plain drag draws instead of moving a window. To drag a window into a zone,
  hold **Alt** or double-tap **Shift** first.

### Custom hands

Drop a PNG of a hand on a stick (fingertip pointing up, stick running down to a wider handle, transparent
background) into `%APPDATA%\TinyHand\hands`. Then choose **Pointer → Reload pointers**. TinyHand measures the
fingertip, wrist and stick from the picture's transparency.

## Automation

`tinyhand://` links are registered for the current user the first time TinyHand runs:

```powershell
Start-Process tinyhand://toggle
```

| Link | Action |
|---|---|
| `tinyhand://on`, `tinyhand://off`, `tinyhand://toggle` | Turn the pointer on, off, or flip it |
| `tinyhand://clear` | Clear the drawing |
| `tinyhand://style/<id>` | Switch to a hand (or `laser`) and turn the pointer on |
| `tinyhand://sound/on`, `/off`, `/toggle` | Tap sound for the current pointer |
| `tinyhand://quit` | Quit TinyHand |

The same commands work as arguments, for example `TinyHand.exe toggle`. If TinyHand isn't running, the link
starts it and then runs the command.

While it runs, TinyHand writes its state to `%APPDATA%\TinyHand\state.json`: `pid`, `on`, `style`, `sound`,
`clickThrough`, and every style with its `id`, `name` and `type`. The file is removed on quit.
Settings live in `%APPDATA%\TinyHand\settings.json` and a log in `%APPDATA%\TinyHand\tinyhand.log`.

## How it works

| macOS original | Windows port |
|---|---|
| Borderless `NSWindow` above everything | Layered, click-through, topmost window (`UpdateLayeredWindowIndirect` with dirty rectangles), drawn with GDI+ on its own render thread, paced by `DwmFlush` |
| `CGEventTap` swallows clicks | `WH_MOUSE_LL` hook on a dedicated thread, installed only while the pointer is on |
| `CGDisplayHideCursor` | System cursors swapped for a blank one with `SetSystemCursor`, then restored with `SPI_SETCURSORS` (also on crash and at the next start) |
| Menu bar icon | Notification-area icon |
| `⌃⌥H`, `⌃⌥X`, `⌘` for arrows, `⌥`-click | `Ctrl+Alt+H`, `Ctrl+Alt+X`, `Ctrl` for arrows, `Alt`-click |

Developer checks (Debug builds only, or build with `-p:DevTools=true`): `TinyHand.exe --render-test <style> out.png [w h]` draws poses to a PNG,
`TinyHand.exe --bench out.txt` times frames at 1080p and 4K, `TinyHand.exe --toolbar-test out.png` renders the toolbar,
`TinyHand.exe --multimon-test out.txt` checks ink across your monitors, and `TinyHand.exe --toolbar-monitors <folder>` places the toolbar on each monitor.

## Tests

```powershell
dotnet test tests/TinyHand.Tests
```

About 140 NUnit tests, a few seconds, no windows or hooks:

- **Clicks** (`ClickRouter`): which presses are swallowed as taps and which reach the app (Alt, click-through,
  toolbar and taskbar, open menus), and that a release always matches its press.
- **Double Shift** (`ShiftTapDetector`): timing windows, and that typing capitals or clicking never toggles.
- **Arm geometry**: the fingertip lands on the cursor on landscape, portrait and ultrawide monitors and while
  pressed; the redraw box contains everything that gets drawn.
- **Rendering**: real frames drawn offscreen and checked pixel by pixel (fingertip, laser, ink).
- **Hand pictures**: landmark measuring, every shipped hand, corrupt and oversized files refused.
- **Commands, settings, ink fading, the watchdog and the tap sound.**

Most of the behaviour lives in small classes with no Windows dependencies (`InputLogic.cs`, `ArmGeometry.cs`,
`Command.cs`, `Watchdog.cs`); the hooks and windows only feed them. One test drives real overlay windows
across monitors and puts a hand on screen briefly, so it is opt-in (category `Desktop`):
`$env:TINYHAND_DESKTOP_TESTS = 1; dotnet test tests/TinyHand.Tests --filter TestCategory=Desktop`.

## Safety

- **Watchdog.** If TinyHand stops responding while the pointer is on (its drawing thread for 2 seconds or its
  UI for 3), a separate thread removes the mouse hooks and restores your cursor, then turns the pointer off and
  tells you so. A hang can never leave you unable to click.
- **Commands only from you.** The pipe that `tinyhand://` links and the command line use accepts connections
  from your own Windows account only, and only the fixed commands listed above.
- **No keystrokes recorded.** The keyboard hook exists only while the pointer is on. It looks only at whether
  Shift went down or up and whether some other key was pressed.
- **No network.** Nothing is downloaded at run time and there is no auto-update. Release builds contain no
  modes that write files.
- **Size limits.** Custom hand pictures over 40 MB, over 8192 px on a side, or over 40 megapixels are skipped.

## Known limits

- Clicks on windows of apps running as administrator may not be blocked unless TinyHand also runs as administrator.
- The Start menu, Action Center and other shell flyouts draw above every app window, so the hand appears under them.

## License

The hand pictures and sounds fetched by `fetch-assets.ps1` come from TinyHand for macOS (MIT, © 2026 Kamran
Ahmed). See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
