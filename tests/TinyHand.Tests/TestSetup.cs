namespace TinyHand.Tests;

/// Runs once before any test in the assembly. NUnit runs tests one at a time unless told
/// otherwise, which matters here: Settings.Current and the log switch are process-wide.
[SetUpFixture]
public class TestSetup
{
    [OneTimeSetUp]
    public void Init()
    {
        Log.Enabled = false; // never write to the user's %APPDATA%\TinyHand\tinyhand.log
        Settings.Current = new Settings();
    }

    /// A fresh copy of the default settings for one test.
    internal static Settings Reset()
    {
        Settings.Current = new Settings();
        return Settings.Current;
    }

    /// For tests that show real windows on this PC's monitors. Opt-in, because they put a hand
    /// on screen for a moment: set TINYHAND_DESKTOP_TESTS=1. Also needs two or more monitors.
    internal static void RequireDesktop()
    {
        if (Environment.GetEnvironmentVariable("TINYHAND_DESKTOP_TESTS") != "1")
            Assert.Ignore("shows windows on screen; set TINYHAND_DESKTOP_TESTS=1 to run");
        if (System.Windows.Forms.Screen.AllScreens.Length < 2)
            Assert.Ignore("needs two or more monitors");
    }
}
