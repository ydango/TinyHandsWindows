# TinyHands for Windows

[![Build and test](https://github.com/ydango/TinyHandsWindows/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/ydango/TinyHandsWindows/actions/workflows/ci.yml?query=branch%3Amain)

A tiny hand on a stick that points at things on your Windows 11 screen, made for screen shares, demos and
recordings.

This is an **unofficial** Windows port of [TinyHand](https://github.com/nilbuild/tinyhand) for macOS by
Kamran Ahmed. It is not affiliated with or endorsed by the original project; all credit for the idea, the
artwork and the sounds goes there.

![A purple hand on a bamboo cane taps a bar chart, draws an arrow and highlights a line of text](docs/demo.gif)

## Download

Get one of these from the [latest release](https://github.com/ydango/TinyHandsWindows/releases/latest). You don't need
to install .NET or have administrator rights.

- **`TinyHands-…-x64-setup.exe`** installs TinyHands for you, with a Start menu entry. To upgrade, run a newer one.
- **`TinyHands-…-x64.zip`** needs no installing. Extract it and run `TinyHands.exe`.

**On an ARM PC**, such as one with a Snapdragon processor, get the ones with **`arm64`** in the name instead of `x64`. If
you're not sure, look in Windows Settings under **System → About**: "System type" says "ARM-based processor". The `x64` ones
may run there too, but more slowly.

A hand icon appears next to the clock, or behind the **^** arrow there. Click it to turn the pointer on, and press
**Esc** to turn it off.

**In a video call, share your whole screen**, or see [Sharing one window](#sharing-one-window). If you share a window the
usual way, the others won't see the hand.

**Windows may warn you the first time.** TinyHands isn't code-signed, so Windows doesn't recognise it and may show
"Windows protected your PC". If you got the file from the link above and are happy to run it, choose **More info → Run
anyway**. If you'd rather not, you can build it yourself.

**To check where a download came from**, use the [GitHub CLI](https://cli.github.com). For releases after v1.2.1, this
confirms that GitHub built the file from the code in this repository:

```powershell
gh attestation verify <downloaded file> --repo ydango/TinyHandsWindows
```

To remove TinyHands, uninstall it in Windows Settings under **Apps → Installed apps**, or delete the folder you
extracted. Your settings and custom hands stay in `%APPDATA%\TinyHands`; delete that folder too if you don't want them.

## Build and run

Requires the .NET 10 SDK.

```powershell
.\scripts\fetch-assets.ps1        # optional: the 36 hand designs and 15 tap sounds from the original (MIT; a 62 MB download, 19 MB kept)
dotnet build -c Release
.\src\TinyHands\bin\Release\net10.0-windows\TinyHands.exe
```

If you skip `scripts/fetch-assets.ps1`, you still get a built-in drawn "Classic" hand, the laser dot and a synthesized tap sound.

To publish a single self-contained folder that runs without .NET installed:

```powershell
dotnet publish src/TinyHands -c Release -r win-x64 --self-contained -o publish
```

For an ARM PC, use `-r win-arm64`.

### What's in the download

The published folder contains:

- TinyHands itself. **It uses no third-party packages.**
- `TinyHandsHelper.exe`, which restores your cursor if TinyHands is ended while the pointer is on.
- Its own copy of .NET 10. Windows Update doesn't update this copy, so .NET security fixes arrive with a new build of
  TinyHands.
- The hand pictures and tap sounds from the original TinyHand, if you fetched them, and the license files.

The setup program is made with [Inno Setup](https://jrsoftware.org/isinfo.php). It installs the same files and adds
Inno Setup's uninstaller.

GitHub's dependency page lists more, because it includes the packages used to build and test TinyHands (such as CsWin32
and NUnit). None of those ship. Every CI build checks this with `scripts/check-shipped.ps1`.

## Use

| | |
|---|---|
| Click the tray icon, or **Ctrl+Alt+H** | Turn the pointer on or off |
| Right-click the tray icon | Menu: pointer, tap sound, size, line or highlighter, line color and thickness, fade time, options, sharing one window, settings |
| Click | Tap (nothing underneath gets clicked) |
| Hold and drag | Draw on the screen |
| Hold and drag with the right button | Draw a rectangle around something |
| Hold **Ctrl** while drawing a line | Add an arrowhead to the end of the line |
| Pen button on the toolbar | Switch between a solid line and a broad yellow highlighter |
| Color button on the toolbar | Choose the color of solid lines |
| Hold **Shift** while drawing | Use the other pen for this line or rectangle only |
| Hold **Alt** while clicking | Click for real |
| Double-tap **Shift** | Let every click through until you double-tap again. Meanwhile, hold **Alt** to draw |
| **Ctrl+Alt+X** | Clear the drawing |
| **Ctrl+Alt+Z**, or the undo button on the toolbar | Undo: take away the last line, or bring back what you just cleared |
| **Esc** | Clear everything and turn the pointer off |

If another app already uses one of these shortcuts, TinyHands tells you and says what to do instead.

While the pointer is on, a toolbar at the bottom of the screen lets you pick a hand or the laser dot, switch
to the highlighter, choose the line color, undo, mute the tap sound, [share one window](#sharing-one-window), or exit.
Clicks on the toolbar, the taskbar and Windows' own pop-ups (Search, Start, notifications,
quick settings, the icons behind the **^** arrow) always go through.

To click and work as usual with the hand on the screen, see [Using the hand as the mouse](#using-the-hand-as-the-mouse).

To keep the toolbar out of screen shares and recordings while you still see it, right-click the tray icon and turn on
**Options → Hide toolbar from viewers**.

The toolbar follows the **Text size** and **Contrast themes** you choose in Windows Settings under Accessibility.

Drawings fade 4.5 seconds after you finish them. To change that, or to keep them until you clear them, right-click
the tray icon and choose **Drawings fade after**. For thinner or thicker lines, choose **Line thickness** there.

**Shift** changes the whole line, including the part already drawn, and letting go changes it back. To keep the
change, release the mouse button first. The highlighter never gets an arrowhead, and neither does a rectangle.

**Ctrl+Alt+Z** takes away the last line you drew. Press it again to take away the one before. After you clear the drawing with
**Ctrl+Alt+X**, it brings back all the lines, on every monitor, and they wait their full time again before they fade. If you
have drawn something since, that goes first. The undo button on the toolbar and **Undo** in the tray menu do the same. Turning the pointer off, with **Esc**
or any other way, removes the lines for good.

The pointer turns off when you lock the PC or it goes to sleep.

### Using the hand as the mouse

Normally a click is only a tap, and dragging draws. To work in your apps with the hand as your mouse pointer, and draw only when
you want to, right-click the tray icon and turn on **Options → Use the hand as the mouse**. It is in the settings window too, and
stays on until you turn it off. While the pointer is on:

| | |
|---|---|
| Click, double-click, right-click or drag | Works in the app underneath, as with your normal mouse |
| Hold **Alt** and drag | Draw a line. Once it has started you can let go of **Alt** |
| Hold **Ctrl+Alt** and drag | Draw a line with an arrowhead. Keep holding **Ctrl** until you release the mouse button |
| Hold **Alt** and drag with the right button | Draw a rectangle |
| Hold **Alt+Shift** and drag | Draw with the other pen: the highlighter, or a line if the highlighter is on |
| Hold **Alt** and click | Tap (nothing underneath gets clicked) |
| Double-tap **Shift** | Switch to taps and drawing without **Alt**, until you double-tap again or turn the pointer off |

The toolbar says **Hold Alt to draw** as a reminder. Anything an app does itself when you hold **Alt** and click or drag isn't
available while the pointer is on.

### Sharing one window

When you share a single window in a call, Windows leaves out everything drawn over it, the hand included. To show the
hand there too:

1. Turn the pointer on, bring the window to the front, and click the share button on the toolbar. Hold the mouse over the button
   to see which window it will share: the one in front on the monitor where the toolbar is.
2. In your call, share the window called **TinyHands view**. It is a live copy of the one you chose, with the hand and your
   drawings on it. It stays exactly behind the real window, so you won't see it; keep working in the real one.

To show a different window, bring it to the front and click the share button again; you don't have to share again in the call.
You can also right-click the tray icon and choose a window from the list under **Share one window**. A PowerPoint slide show is a window
of its own, so share that one once it has started. When it ends, the copy goes back to the window before it.
**Stop sharing**, at the top of the same list, closes the copy.

The others don't see the app's own menus and pop-ups, because those are separate windows. While the real window is
minimized, they see it as it last was.

### Settings

Right-click the tray icon and choose **Settings…** to see everything in one window. Changes apply right away. You can
keep the window open while the pointer is on: clicks on it work normally. It also shows which version you have, with
links to this page and to the releases.

Solid lines match the pointer's own color unless you pick another: red, orange, yellow, green, blue, purple, white or
black. The highlighter is always yellow. Picking a color from the toolbar or the menu also switches back to a solid line.

Every hand sits on a bamboo cane. To see each hand's own stick instead, right-click the tray icon and turn off
**Options → Bamboo handle**.

### Multiple monitors

- The hand, the toolbar and the drawing follow the mouse to whichever monitor it is on.
- A drawing stays on the monitor where you made it, and keeps fading there, while you point somewhere else.
  **Ctrl+Alt+X** and **Esc** clear every monitor, and **Ctrl+Alt+Z** undoes the last line on any of them.
- The hand is sized from your main monitor's shorter side and is the same size on every monitor, adjusted for
  each one's Windows display scaling.
- If you add, remove or rearrange monitors, TinyHands picks up the new layout.
- PowerToys FancyZones needs no setup. TinyHands' windows are tool windows, which FancyZones never snaps.
  While the pointer is on, a plain drag draws instead of moving a window. To drag a window into a zone,
  hold **Alt** or double-tap **Shift** first.

### Custom hands

Drop a PNG of a hand on a stick (fingertip pointing up, stick running down to a wider handle, transparent
background) into `%APPDATA%\TinyHands\hands`. Then right-click the tray icon and choose **Pointer → Reload pointers**.
Do the same after changing a picture. TinyHands measures the fingertip, wrist and stick from the picture's transparency.

## Automation

`tinyhands://` links are registered for the current user the first time TinyHands runs:

```powershell
Start-Process tinyhands://toggle
```

| Link | Action |
|---|---|
| `tinyhands://on`, `tinyhands://off`, `tinyhands://toggle` | Turn the pointer on, off, or flip it |
| `tinyhands://clear` | Clear the drawing |
| `tinyhands://style/<id>` | Switch to a hand (or `laser`) and turn the pointer on |
| `tinyhands://sound/on`, `/off`, `/toggle` | Tap sound for the current pointer |
| `tinyhands://pen/line`, `/highlighter`, `/toggle` | What dragging draws |
| `tinyhands://quit` | Quit TinyHands |

The same commands work as arguments, for example `TinyHands.exe toggle`. If TinyHands isn't running, the link
starts it and then runs the command.

While it runs, TinyHands writes its state to `%APPDATA%\TinyHands\state.json`: `pid`, `on`, `style`, `sound`,
`clickThrough`, `pen`, and every style with its `id`, `name` and `type`. The file is removed on quit.
Settings live in `%APPDATA%\TinyHands\settings.json` (if that file is ever damaged, TinyHands starts with the defaults and
keeps the old file as `settings.damaged.json`) and a log in `%APPDATA%\TinyHands\tinyhands.log`.

## How it works

| macOS original | Windows port |
|---|---|
| Borderless `NSWindow` above everything | Layered, click-through, topmost window (`UpdateLayeredWindowIndirect` with dirty rectangles), drawn with GDI+ on its own render thread, paced by `DwmFlush` |
| `CGEventTap` swallows clicks | `WH_MOUSE_LL` hook on a dedicated thread, installed only while the pointer is on |
| `CGDisplayHideCursor` | System cursors swapped for a blank one with `SetSystemCursor`, then restored with `SPI_SETCURSORS` (also after a crash or if TinyHands is killed, and at the next start) |
| Menu bar icon | Notification-area icon |
| `⌃⌥H`, `⌃⌥X`, `⌘` for arrows, `⌥`-click | `Ctrl+Alt+H`, `Ctrl+Alt+X`, `Ctrl` for arrows, `Alt`-click |

The highlighter and the bamboo handle are additions in this port. The original's guided way to make a hand with
ChatGPT is not included, but you can add your own picture (see [Custom hands](#custom-hands)).

## Contributing

[Report a bug or suggest a feature](https://github.com/ydango/TinyHandsWindows/issues/new/choose). To change the code, see
[CONTRIBUTING.md](docs/CONTRIBUTING.md) for how it is organised, how to run the tests, and the developer-only checks.
Please follow the [code of conduct](docs/CODE_OF_CONDUCT.md).

## Safety

To report a security problem, see [SECURITY.md](docs/SECURITY.md).

- **Watchdog.** If TinyHands stops responding while the pointer is on (its drawing thread for 2 seconds or its
  UI for 3), a separate thread removes the mouse hooks and restores your cursor, then turns the pointer off and
  tells you so. A hang can never leave you unable to click.
- **Your cursor comes back.** If TinyHands is ended while the pointer is on, for example in Task Manager, a small helper restores
  your normal cursor straight away. The helper, `TinyHandsHelper.exe`, starts when you first turn the pointer on, does nothing
  but wait, and ends when TinyHands does.
- **Commands only from you.** The pipe that `tinyhands://` links and the command line use accepts connections
  from your own Windows account only, and only the fixed commands listed above.
- **No keystrokes recorded.** The keyboard hook exists only while the pointer is on. It looks only at whether
  Shift went down or up and whether some other key was pressed. While the pointer is on, TinyHands also checks
  whether Ctrl, Shift or Alt is held. The only key it ever presses is one that does nothing: when you draw with Alt held, that
  stops the app underneath from opening its menu.
- **No network.** Nothing is downloaded at run time and there is no auto-update. The links in the settings window open in
  your browser, and only when you click them. Release builds contain no
  commands that write to a path they are given.
- **Size limits.** Custom hand pictures must be real PNG files. Those over 40 MB, over 8192 px on a side, or over
  40 megapixels are skipped.

## Known limits

- If you share a window directly, the hand isn't in it. See [Sharing one window](#sharing-one-window).
- On keyboards where **AltGr+H** types a character, such as French (Standard), it turns the pointer on or off instead. The same
  goes for **AltGr+X** and **AltGr+Z**, on more keyboards, but only while the pointer is on.
- Clicks on windows of apps running as administrator may not be blocked unless TinyHands also runs as administrator.
  Running it that way isn't recommended: any program you run can change TinyHands' files, and would gain those rights.
- The Start menu, Action Center and other shell flyouts draw above every app window, so the hand appears under them.

## License

MIT; see [LICENSE](LICENSE). The arm geometry is ported from TinyHand for macOS, and the hand pictures and
sounds fetched by `scripts/fetch-assets.ps1` come from it (MIT, © 2026 Kamran Ahmed). See
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
