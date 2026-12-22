namespace TinyHands.Tests;

/// Runs once before any test in the assembly. NUnit runs tests one at a time unless told
/// otherwise, which matters here: Settings.Current and the log switch are process-wide.
[SetUpFixture]
public class TestSetup
{
    private string _folder = null!;

    [OneTimeSetUp]
    public void Init()
    {
        // No test may touch the user's own %APPDATA%\TinyHands.
        _folder = Directory.CreateTempSubdirectory("tinyhands-tests-").FullName;
        Settings.Directory = _folder;
        Log.Enabled = false;
        TapSound.Muted = true;
        System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.PerMonitorV2); // as the app does, before any window opens
        Settings.Current = new Settings();
    }

    [OneTimeTearDown]
    public void RemoveFolder() => Directory.Delete(_folder, recursive: true);

    /// A fresh copy of the default settings for one test.
    internal static Settings Reset()
    {
        Settings.Current = new Settings();
        return Settings.Current;
    }

    /// The names of the on/off settings that something changes.
    internal static string[] SwitchesChangedBy(Action change)
    {
        var switches = typeof(Settings).GetProperties().Where(p => p.PropertyType == typeof(bool) && !p.GetMethod!.IsStatic).ToList();
        var before = switches.Select(p => (bool)p.GetValue(Settings.Current)!).ToList();
        change();
        return [.. switches.Where((p, i) => (bool)p.GetValue(Settings.Current)! != before[i]).Select(p => p.Name)];
    }

    /// For tests that show real windows on this PC's monitors. Opt-in, because they put a hand
    /// on screen for a moment: set TINYHANDS_DESKTOP_TESTS=1. Also needs two or more monitors.
    internal static void RequireDesktop()
    {
        if (Environment.GetEnvironmentVariable("TINYHANDS_DESKTOP_TESTS") != "1")
            Assert.Ignore("shows windows on screen; set TINYHANDS_DESKTOP_TESTS=1 to run");
        if (System.Windows.Forms.Screen.AllScreens.Length < 2)
            Assert.Ignore("needs two or more monitors");
    }
}
