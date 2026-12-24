using System.Diagnostics;
using System.Runtime.CompilerServices;
using TinyHands;
using TinyHands.Tests;
using static TinyHands.Tests.Desktop;

namespace TinyHands.Tests
{
    /// Crashes the real TinyHands.exe while the cursor is hidden. One of the end-to-end tests, because it hides the
    /// real cursor. <see cref="StartupHook"/>, below, runs inside TinyHands.exe and does the crashing.
    [Category("EndToEnd")]
    public class CrashTests : AppFolderTests
    {
        internal const string HowVariable = "TINYHANDS_TEST_CRASH", SignalVariable = "TINYHANDS_TEST_SIGNAL",
            FolderVariable = "TINYHANDS_TEST_FOLDER", LinkKeyVariable = "TINYHANDS_TEST_LINK_KEY";

        [OneTimeSetUp]
        public void OnlyWhenAsked()
        {
            if (Environment.GetEnvironmentVariable("TINYHANDS_E2E_TESTS") != "1")
                Assert.Ignore("hides the cursor; set TINYHANDS_E2E_TESTS=1 to run");
            using var claim = SingleInstance.TryClaim(); // let go at once: TinyHands.exe needs it
            if (claim == null) Assert.Fail("Quit TinyHands first.");
        }

        // One for each way out that Program.Main guards. An error on the UI thread doesn't end TinyHands; the others do.
        [TestCase("error on the UI thread", false)]
        [TestCase("error on another thread", true)]
        [TestCase("sudden exit", true)]
        [TestCase("killed", true)] // as Task Manager does: only the helper can give the cursor back
        public void A_crash_gives_the_cursor_back(string how, bool ends)
        {
            Settings.Update(s => (s.HintShown, s.HandSound) = (true, false));
            using var registry = new OwnRegistryKey();
            var signalName = $"TinyHandsTest-{Guid.NewGuid():N}";
            using var signal = new EventWaitHandle(false, EventResetMode.ManualReset, signalName);
            CursorHider.Restore();
            Assert.That(ArrowIsVisible(), Is.True, "the cursor is there to begin with");
            var mouseBefore = Cursor.Position;
            var screen = Screen.PrimaryScreen!.Bounds;
            Cursor.Position = new Point(screen.X + screen.Width / 2, screen.Y + screen.Height / 2); // away from the taskbar and toolbar

            using var app = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "TinyHands.exe"), "on")
            {
                UseShellExecute = false,
                Environment =
                {
                    ["DOTNET_STARTUP_HOOKS"] = typeof(CrashTests).Assembly.Location,
                    [HowVariable] = how,
                    [SignalVariable] = signalName,
                    [FolderVariable] = Settings.Directory,
                    [LinkKeyVariable] = UrlScheme.Key,
                },
            })!;
            try
            {
                Eventually(() => app.HasExited || !ArrowIsVisible(), "the pointer is on and the cursor hidden", withinMs: 15000);
                Assert.That(app.HasExited, Is.False, "it started");

                if (how == "killed") app.Kill();
                else signal.Set();

                Eventually(ArrowIsVisible, "the cursor is back");
                if (how.StartsWith("error", StringComparison.Ordinal)) Eventually(() => ReadLog().Contains("planted"), "the error is in the log", seen: ReadLog);
                if (ends)
                {
                    Assert.That(app.WaitForExit(15000), Is.True, "it ended");
                }
                else
                {
                    Eventually(() => ReadLog().Contains("pointer off"), "the pointer is off, so clicks work again", seen: ReadLog);
                    Assert.That(app.WaitForExit(500), Is.False, "it carries on");
                }
            }
            finally
            {
                if (!app.HasExited) app.Kill();
                app.WaitForExit();
                CursorHider.Restore();
                Cursor.Position = mouseBefore;
            }
        }

        /// Without getting in the way if TinyHands is writing to it.
        private static string ReadLog()
        {
            using var log = new FileStream(InAppFolder("tinyhands.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return new StreamReader(log).ReadToEnd();
        }
    }
}

/// .NET runs this inside TinyHands.exe, before its Main, because <see cref="CrashTests"/> sets DOTNET_STARTUP_HOOKS.
/// It has to have this name and no namespace.
internal static class StartupHook
{
    public static void Initialize()
    {
        // TinyHandsHelper.exe gets the same environment, but it has nothing to do with this, nor what it would need for it.
        if (Path.GetFileName(Environment.ProcessPath) == "TinyHands.exe") Prepare();
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // or .NET could look for Windows Forms in the helper, which doesn't have it
    private static void Prepare()
    {
        // As the tests do: stay away from the user's settings and links.
        Settings.Directory = Environment.GetEnvironmentVariable(CrashTests.FolderVariable)!;
        UrlScheme.Key = Environment.GetEnvironmentVariable(CrashTests.LinkKeyVariable)!;
        var how = Environment.GetEnvironmentVariable(CrashTests.HowVariable);
        if (how != "killed") CursorGuard.Exe = null; // or the helper would hide that TinyHands failed to do it itself
        var signal = EventWaitHandle.OpenExisting(Environment.GetEnvironmentVariable(CrashTests.SignalVariable)!);
        new Thread(() =>
        {
            signal.WaitOne();
            if (how == "sudden exit") Environment.Exit(3);
            if (how == "error on another thread") throw new InvalidOperationException("planted");
            SpinWait.SpinUntil(() => Application.OpenForms.Count > 0); // the toolbar shows just after the cursor hides
            Application.OpenForms[0]!.BeginInvoke(() => throw new InvalidOperationException("planted"));
        })
        { IsBackground = true }.Start();
    }
}
