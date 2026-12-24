# Contributing

<!-- Full links, because GitHub also shows this page in places where links relative to docs/ break. -->

Thanks for helping. This page covers building, testing and the conventions the code follows. For how the
pieces fit together, read [ARCHITECTURE.md](https://github.com/ydango/TinyHandsWindows/blob/main/docs/ARCHITECTURE.md) first. Run the commands from the top folder of the repository.

## Code map

```
src/TinyHands/
  App/         Program (startup), TrayApp (wires everything), TrayMenu, TrayIcon, Toolbar, AccessibilitySettings (text size and contrast themes), Thumbnails, Hotkeys, TakenShortcuts, Messages (what to tell the user),
               Settings, Options (every on/off option), SettingsWindow, HelpWindow, SharedView and OpenWindows (sharing one window with the hand on it), StartWithWindows, About (version and GitHub links), Command, SingleInstance, UrlScheme,
               AppPackage, StateFile, BusyFile, TapSound, SoundOutput (keeps it awake for the next tap), Watchdog, Log, DevTools
  Input/       InputHook (low-level hooks), ClickRouter, ShiftTapDetector, CursorHider, CursorGuard (starts the helper),
               PassThroughAreas (where clicks always go through), SystemPopups (finds an open Search, Start and so on)
  Pointer/     Tuning (every look-and-feel number), PointerController (how the hand moves and taps),
               ArmGeometry, PointerStyles, HandAsset (a hand's picture), HandMeasurer (finds the fingertip and
               stick in it), HandShadow, ClassicHand (the drawn hand), Bamboo (draws the cane),
               Ink (lines, arrows, rectangles and the highlighter), InkColors, LineThicknesses
  Rendering/   Overlay (ties the render side together), RenderThread, MonitorSurfaces, PointerPainter,
               DrawingHelpers (rounded rectangles, round pens, the icon font)
  Interop/     Win32 (helpers); the Windows API itself is generated from NativeMethods.txt by CsWin32
src/TinyHandsHelper/     a tiny program that waits for TinyHands to end and restores the cursor, in case it was killed
tests/TinyHands.Tests/   one test file per class with logic; RandomInputTests, which makes up input; and EndToEndTests, which
                         uses the real mouse and keyboard
packaging/setup/         the setup program's script (Inno Setup)
packaging/msix/          the manifest and logos for the Windows package (MSIX)
scripts/                 fetch the hands and sounds, run the tests unseen, measure coverage, build the setup program and the package
```

## Build

You need Windows 10 or 11 and the .NET 10 SDK (`global.json` pins the major version).

```powershell
.\scripts\fetch-assets.ps1         # the hand pictures and sounds from the original project (62 MB to download)
dotnet build                       # Debug: includes the developer checks below
dotnet build -c Release            # what users get
.\src\TinyHands\bin\Debug\net10.0-windows\TinyHands.exe
```

Open `TinyHands.slnx` in Visual Studio 2026 or Rider to get both projects. Visual Studio 2022 doesn't support
.NET 10 projects.

Warnings are errors, so a build with a warning fails. Fix the warning rather than suppressing it; if a
suppression really is right, put it next to the code with a comment saying why.

## Test

```powershell
dotnet test
```

More than 400 NUnit tests run in about fifteen seconds without hooking the mouse. A few start the whole app, so its tray icon
shows for a moment. They use folders, registry keys and pipe names of their own, so they never touch your settings
or a running TinyHands. One more drives real overlay windows on
your monitors and briefly puts a hand on screen, so it only runs when you ask for it:

```powershell
$env:TINYHANDS_DESKTOP_TESTS = 1; dotnet test --filter TestCategory=Desktop
```

To keep all test windows off your screen while you work, run the tests on a hidden desktop. That works for the
multi-monitor test too, but not for the end-to-end tests. It takes the same options as `dotnet test`:

```powershell
.\scripts\test-hidden.ps1
```

`RandomInputTests` does simple fuzz testing. [FsCheck](https://fscheck.github.io/FsCheck/) makes up thousands of commands,
settings files and pictures, different each time, and checks that each is either used safely or refused. So it can fail on
code that passed before: that is a real bug, or a rule in the test that is wrong. The message shows the smallest input that
still fails, and a seed to try it again. Fix the cause, and add that input as an ordinary test. If you add something else
that reads files or messages from outside, add a rule for it there.

The end-to-end tests run the whole app over a window that counts the clicks it gets, and use the real mouse and
keyboard: a click must not get through, Alt+click must get through once, and if TinyHands freezes or crashes the
mouse and cursor must come back. They take over the mouse for about fifteen seconds, so quit TinyHands first and
leave the mouse alone:

```powershell
$env:TINYHANDS_E2E_TESTS = 1; dotnet test --filter TestCategory=EndToEnd
```

GitHub runs them on every push. If one fails there, a picture of its screen is with the test results.

To see how much of the code the tests run:

```powershell
.\scripts\coverage.ps1    # add -Details to list every file, -EndToEnd to run those tests too
```

CI runs the same script with both, shows the table on the build's page, and fails if the normal tests run less than 90% of the
logic classes (everything in `Pointer/`, plus `ClickRouter`, `ShiftTapDetector`, `Command`, `SingleInstance`,
`StateFile` and `BusyFile`). The end-to-end tests don't count towards that, because they run a lot of code without checking what it
decides. The rest has no minimum: it is mostly calls to Windows, which are better checked by running the app. If you add a class with
logic outside `Pointer/`, add it to `$logic` at the top of the script. Coverage shows that a line ran, not that
a test would notice it going wrong, so don't write tests only to raise the number.

[Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/) checks that instead. It plants small bugs in
the logic classes, one at a time, and reports the ones no test noticed:

```powershell
dotnet tool restore        # once
dotnet stryker --config-file tests/stryker-config.json    # about 5 minutes; opens nothing, writes an HTML report to StrykerOutput\
```

GitHub runs it every Monday (`.github/workflows/mutation.yml`) and on pull requests that change the version of Stryker, such
as Dependabot's. You can also start it by hand from the Actions page. It
fails if the tests catch less than 70% of the planted bugs. Don't aim for 100%: many of the rest are harmless, such as
a colour, a name, or `<` instead of `<=` on a pixel. It leaves out `RandomInputTests`, whose results differ each time. The list of classes is in `tests/stryker-config.json`; keep it in step
with `$logic` in `scripts/coverage.ps1`. `Bamboo` is left out because it is nearly all shading.

New behaviour should come with a test. The code is arranged so that most decisions (what a click does, where
the hand goes, how ink fades) live in small classes that take plain values and return plain values, with the
Windows-facing code only feeding them. Put new logic there, not inside a hook callback or a window procedure.

## Calling Windows

[CsWin32](https://github.com/microsoft/CsWin32) generates the Windows declarations at build time, with the
right types and documentation, from Microsoft's own metadata. To use another function, constant or struct,
add its name to `src/TinyHands/NativeMethods.txt` and call it as `PInvoke.TheFunction(...)`. Go to Definition
shows the generated code. The one exception is `GetWindowBand` in `SystemPopups.cs`, declared by hand because
Microsoft doesn't document it.

## Style

Follow Microsoft's [C# coding conventions](https://learn.microsoft.com/dotnet/csharp/fundamentals/coding-style/coding-conventions).
`.editorconfig` holds the layout and naming rules. Before you push:

```powershell
dotnet format
```

CI fails if `dotnet format whitespace --verify-no-changes` finds anything.

The build also runs .NET's code analysis (the successor to FxCop) at the Recommended level, and any finding stops the
build. Fix it if you can. If the rule is wrong for that spot, add a `SuppressMessage` with the reason, as in
`RenderThread.cs`. Two rules are turned off for the tests, in `.editorconfig`.

## Developer checks

Debug builds (or `dotnet build -c Release -p:DevTools=true`) include a few self-checks that write files. They
are left out of Release builds on purpose, so a shipped exe has no command that writes to a path it is given.

| Command | What it does |
|---|---|
| `TinyHands.exe --render-test <style> out.png [w h]` | Draws the pointer at a few positions, plus an arrow, to a PNG |
| `TinyHands.exe --bench out.txt` | Times frames at 1080p and 4K for every style |
| `TinyHands.exe --toolbar-test out.png` | Renders the toolbar |
| `TinyHands.exe --settings-test out.png` | Renders the settings window |
| `TinyHands.exe --multimon-test out.txt` | Checks that ink stays on its own monitor |
| `TinyHands.exe --toolbar-monitors <folder>` | Places the toolbar on each monitor and screenshots it |
| `TinyHands.exe --package-logos packaging/msix/Images` | Redraws the logos for the Windows package from the tray icon |
| `TinyHands.exe --app-icon src/TinyHands/TinyHands.ico` | Redraws the exe's icon from the tray icon |
| `TinyHands.exe debug-hang-render` / `debug-hang-ui` | Freezes a thread so you can watch the watchdog release the mouse |

## Pull requests

Everyone taking part is expected to follow the [code of conduct](https://github.com/ydango/TinyHandsWindows/blob/main/docs/CODE_OF_CONDUCT.md).
For anything bigger than a small fix, open an issue first, so you don't spend time on something that won't be merged.

- Keep each PR to one change, and say in the description how you checked it.
- No third-party packages ship with TinyHands, and CI fails if one would (`scripts/check-shipped.ps1`). Packages that are only
  used to build or test are fine. Each project's `packages.lock.json` records them, with the packages they need and their
  fingerprints, and GitHub's builds fail if anything differs. Building updates those files when you add or change a
  package: commit them too. Dependabot updates them in its own pull requests.
- CI builds, runs the tests, checks coverage, and uploads a ready-to-run `TinyHands-x64` folder you can try. It does the
  same on an ARM PC, for `TinyHands-arm64`.
- The hand pictures and sounds belong to the original project and are not committed; `scripts/fetch-assets.ps1`
  downloads them from a pinned commit. It also clears the colours stored in the see-through parts of the pictures, which
  makes the files 70% smaller without changing how a hand looks, and fills in the plush hand's white stitches, most of which
  are holes in the original.

## Building the setup program

You need [Inno Setup 6](https://jrsoftware.org/isinfo.php): `winget install JRSoftware.InnoSetup`. Then:

```powershell
dotnet publish src/TinyHands -c Release -r win-x64 --self-contained -o publish/TinyHands
.\scripts\build-setup.ps1
```

This writes `publish/TinyHands-setup.exe`. The script is `packaging/setup/TinyHands.iss`, and
[ARCHITECTURE.md](https://github.com/ydango/TinyHandsWindows/blob/main/docs/ARCHITECTURE.md#the-setup-program) explains what it does besides copying files. CI builds it,
installs it and uninstalls it, on both kinds of PC. For ARM PCs, publish with `-r win-arm64` first; that setup program
refuses to run on others. If you change the script, also try upgrading and uninstalling while TinyHands is running.

## Building a Windows package (MSIX)

This is experimental: TinyHands isn't in the Microsoft Store, and releases don't contain this package. To build a test
package you need the Windows SDK or Visual Studio:

```powershell
.\scripts\build-package.ps1
```

It writes `publish/TinyHands.msix`, which isn't signed, and the same files unpacked in `publish/package`. To try it, turn
on Developer Mode in Windows Settings, quit TinyHands if it is running, and install the unpacked files:

```powershell
Add-AppxPackage -Register publish/package/AppxManifest.xml
```

Remove it with `Get-AppxPackage TinyHands.Test | Remove-AppxPackage`, which also deletes its settings.
To run Microsoft's Store checks on the installed package, quit TinyHands and use a terminal opened as administrator. The
tool comes with the Windows SDK, starts TinyHands by itself and takes a few minutes:

```powershell
$kit = "${env:ProgramFiles(x86)}\Windows Kits\10\App Certification Kit"
& $kit\appcert.exe reset
& $kit\appcert.exe test -packagefullname (Get-AppxPackage TinyHands.Test).PackageFullName -reportoutputpath "$PWD\publish\store-checks.xml"
```

The overall result should be a pass. The optional "Blocked executables" check fails, because .NET contains code that can
start other programs, and TinyHands uses it to open the hands folder and Windows Settings.

[ARCHITECTURE.md](https://github.com/ydango/TinyHandsWindows/blob/main/docs/ARCHITECTURE.md#running-as-a-windows-package) explains what differs from the zip.

## Making a release

Set the new version in `Directory.Build.props`, push that to `main`, and wait for the build to pass. The
files in a release get their version from the tag, whatever the project says, but your own builds and test packages use it.

Then push a tag with the version number:

```powershell
git tag v1.2.3
git push origin v1.2.3
```

GitHub tests and builds that version, then puts four files in a **draft** on the Releases page: a zip and a setup program,
each for ordinary PCs and for ARM PCs (`.github/workflows/release.yml`). Check it, edit the notes, and publish it. GitHub
also records where the files were built, so anyone can check a download.

Only the second of its two jobs may publish anything, and that one runs no code from this repository. All workflows name
each GitHub action by its exact commit, which nobody can change later; Dependabot keeps them up to date.

Test the files before you publish. After that, GitHub doesn't let anyone change the files or move the tag, so a fix needs
a new version.
