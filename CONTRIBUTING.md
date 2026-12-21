# Contributing

Thanks for helping. This page covers building, testing and the conventions the code follows. For how the
pieces fit together, read [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) first.

## Code map

```
src/TinyHand/
  App/         Program (startup), TrayApp (wires everything), TrayMenu, TrayIcon, Toolbar, Hotkeys,
               Settings, Command, SingleInstance, UrlScheme, StateFile, TapSound, Watchdog,
               Log, DevTools
  Input/       InputHook (low-level hooks), ClickRouter, ShiftTapDetector, CursorHider,
               SystemPopups (finds an open Search, Start and so on)
  Pointer/     Tuning (every look-and-feel number), PointerController (how the hand moves and taps),
               ArmGeometry, HandAsset, Bamboo (draws the cane), PointerStyles,
               Ink (lines, arrows and the highlighter)
  Rendering/   Overlay (ties the render side together), RenderThread, MonitorSurfaces, PointerPainter,
               DrawingHelpers (rounded rectangles, round pens, the icon font)
  Interop/     Win32 (helpers); the Windows API itself is generated from NativeMethods.txt by CsWin32
tests/TinyHand.Tests/   one test file per class with logic
```

## Build

You need Windows 10 or 11 and the .NET 10 SDK (`global.json` pins the major version).

```powershell
.\fetch-assets.ps1                 # the hand pictures and sounds from the original project (~65 MB)
dotnet build                       # Debug: includes the developer checks below
dotnet build -c Release            # what users get
.\src\TinyHand\bin\Debug\net10.0-windows\TinyHand.exe
```

Open `TinyHand.slnx` in Visual Studio 2026 or Rider to get both projects. Visual Studio 2022 doesn't support
.NET 10 projects.

Warnings are errors, so a build with a warning fails. Fix the warning rather than suppressing it; if a
suppression really is right, put it next to the code with a comment saying why.

## Test

```powershell
dotnet test
```

About 210 NUnit tests run in a few seconds without windows or hooks. They use temporary folders and their own
pipe names, so they never touch your settings or a TinyHand that is running. One more drives real overlay windows on
your monitors and briefly puts a hand on screen, so it only runs when you ask for it:

```powershell
$env:TINYHAND_DESKTOP_TESTS = 1; dotnet test --filter TestCategory=Desktop
```

To see how much of the code the tests run:

```powershell
.\coverage.ps1            # add -Details to list every file
```

CI runs the same script, shows the table on the build's page, and fails if the tests run less than 90% of the
logic classes (everything in `Pointer/`, plus `ClickRouter`, `ShiftTapDetector`, `Command`, `SingleInstance` and
`StateFile`). The rest has no minimum: it is mostly calls to Windows, which are better checked by running the app. If you add a class with
logic outside `Pointer/`, add it to `$logic` at the top of the script. Coverage shows that a line ran, not that
a test would notice it going wrong, so don't write tests only to raise the number.

New behaviour should come with a test. The code is arranged so that most decisions (what a click does, where
the hand goes, how ink fades) live in small classes that take plain values and return plain values, with the
Windows-facing code only feeding them. Put new logic there, not inside a hook callback or a window procedure.

## Calling Windows

[CsWin32](https://github.com/microsoft/CsWin32) generates the Windows declarations at build time, with the
right types and documentation, from Microsoft's own metadata. To use another function, constant or struct,
add its name to `src/TinyHand/NativeMethods.txt` and call it as `PInvoke.TheFunction(...)`. Go to Definition
shows the generated code. The one exception is `GetWindowBand` in `SystemPopups.cs`, declared by hand because
Microsoft doesn't document it.

## Formatting

`.editorconfig` holds the rules. Before you push:

```powershell
dotnet format
```

CI fails if `dotnet format whitespace --verify-no-changes` finds anything.

## Developer checks

Debug builds (or `dotnet build -c Release -p:DevTools=true`) include a few self-checks that write files. They
are left out of Release builds on purpose, so a shipped exe has no command that writes to a path it is given.

| Command | What it does |
|---|---|
| `TinyHand.exe --render-test <style> out.png [w h]` | Draws the pointer at a few positions, plus an arrow, to a PNG |
| `TinyHand.exe --bench out.txt` | Times frames at 1080p and 4K for every style |
| `TinyHand.exe --toolbar-test out.png` | Renders the toolbar |
| `TinyHand.exe --multimon-test out.txt` | Checks that ink stays on its own monitor |
| `TinyHand.exe --toolbar-monitors <folder>` | Places the toolbar on each monitor and screenshots it |
| `TinyHand.exe debug-hang-render` / `debug-hang-ui` | Freezes a thread so you can watch the watchdog release the mouse |

## Pull requests

- Keep each PR to one change, and say in the description how you checked it.
- CI builds, runs the tests, checks coverage, and uploads a ready-to-run `TinyHand-win-x64` folder you can try.
- The hand pictures and sounds belong to the original project and are not committed; `fetch-assets.ps1`
  downloads them from a pinned commit.
