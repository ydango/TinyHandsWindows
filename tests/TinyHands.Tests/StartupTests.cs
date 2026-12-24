using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using static TinyHands.Tests.Desktop;

namespace TinyHands.Tests;

/// Starts and quits the whole app, with the pointer off, so nothing is hooked and only the tray icon shows.
/// It gets names, a folder and a registry key of its own, so a copy of TinyHands that is running never notices.
/// Never send a command that turns the pointer on, as "on" and "style" do: that hides the real cursor.
public class StartupTests : AppFolderTests
{
    private string _name = null!;
    private string OldName => $"{_name}-old";
    private OwnRegistryKey _registry = null!;
    private Action _realReload = null!;
    private int _cursorRepairs;
    private bool _arrowWasVisible;
    private Thread? _app;
    private TrayApp? _trayApp;
    private Exception? _failure;

    [SetUp]
    public void Prepare()
    {
        _name = $"TinyHandsTest-{Guid.NewGuid():N}"; // new each time: the last test's app still listens under its own
        _registry = new OwnRegistryKey();
        _realReload = CursorHider.Reload;
        CursorHider.Reload = () => Interlocked.Increment(ref _cursorRepairs);
        _cursorRepairs = 0;
        _arrowWasVisible = ArrowIsVisible();
        _app = null;
        _trayApp = null;
        _failure = null;
        // No messages: neither the welcome, nor that a copy of TinyHands that is running has the shortcuts.
        Settings.Update(s => (s.HintShown, s.TakenShortcutsShown) = (true, "Ctrl+Alt+H, Ctrl+Alt+X, Ctrl+Alt+Z"));
    }

    [TearDown]
    public void CleanUp()
    {
        try
        {
            if (_app is { IsAlive: true }) Quit();
            Assert.That(_failure, Is.Null);
        }
        finally
        {
            CursorHider.Reload = _realReload;
            _registry.Dispose();
        }
        if (_arrowWasVisible && !ArrowIsVisible())
        {
            CursorHider.Restore();
            Assert.Fail("The test turned the pointer on, which hid the real cursor.");
        }
    }

    private void Start(string? command = null)
    {
        TestSetup.Reset(); // only what was saved counts
        _app = new Thread(() =>
        {
            try
            {
                using var claim = SingleInstance.TryClaim(_name, OldName)!;
                Program.Run(claim, command, app => _trayApp = app);
            }
            catch (Exception e)
            {
                _failure = e; // or it would end the test run
            }
        })
        { IsBackground = true, Name = "TinyHands under test" };
        _app.SetApartmentState(ApartmentState.STA);
        _app.Start();
        Eventually(() => _failure != null || (_trayApp != null && File.Exists(StateFile.FilePath)), "TinyHands started");
        Assert.That(_failure, Is.Null);
    }

    /// As a later launch or a tinyhands:// link does.
    private bool Send(string command) => SingleInstance.Send(command, _name, OldName);

    private void Quit()
    {
        Assert.That(Send("quit"), Is.True);
        Assert.That(_app!.Join(10000), Is.True, "TinyHands quit");
    }

    /// Reads state.json, which the app may be writing at that moment.
    private static T? State<T>(string name)
    {
        try
        {
            using var state = JsonDocument.Parse(File.ReadAllText(StateFile.FilePath));
            return state.RootElement.GetProperty(name).Deserialize<T>();
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return default;
        }
    }

    [Test]
    public void Starts_with_the_pointer_off_and_the_saved_settings()
    {
        Settings.Update(s => s.Style = PointerStyles.LaserId);
        Start();
        Eventually(() => State<string>("style") == PointerStyles.LaserId, "the saved pointer is in use");
        Assert.That(State<bool>("on"), Is.False);
    }

    [Test]
    public void Repairs_the_cursors_a_crash_may_have_left_blank()
    {
        Start();
        Assert.That(_cursorRepairs, Is.EqualTo(1));
    }

    [Test]
    public void Sets_up_links_to_this_exe()
    {
        Start();
        using var key = Registry.CurrentUser.OpenSubKey($@"{UrlScheme.Key}\shell\open\command");
        Assert.That(key?.GetValue(null), Is.EqualTo($"\"{Environment.ProcessPath}\" \"%1\""));
    }

    /// AltGr with these keys types a letter on many keyboards, and Windows sees AltGr as Ctrl+Alt.
    [TestCase('X'), TestCase('Z'), Apartment(ApartmentState.STA)]
    public void Leaves_the_drawing_shortcuts_to_others_while_the_pointer_is_off(char letter)
    {
        var key = (VIRTUAL_KEY)letter;
        const HOT_KEY_MODIFIERS ctrlAlt = HOT_KEY_MODIFIERS.MOD_CONTROL | HOT_KEY_MODIFIERS.MOD_ALT;
        using var other = new Hotkeys(_ => { });
        if (!other.Register(1, ctrlAlt, key)) Assert.Ignore("another app has it, perhaps a copy of TinyHands");
        other.Unregister(1);
        Start();
        Assert.That(other.Register(1, ctrlAlt, key), Is.True);
        other.Unregister(1);
    }

    [Test]
    public void Carries_out_the_command_it_was_started_with()
    {
        Start("tinyhands://pen/highlighter");
        Eventually(() => State<string>("pen") == "highlighter", "the command was carried out");
    }

    [Test]
    public void Carries_out_commands_from_later_launches()
    {
        Start();
        Assert.That(Send("tinyhands://pen/highlighter"), Is.True);
        Eventually(() => State<string>("pen") == "highlighter", "the first command was carried out");
        Assert.That(Send("pen/line"), Is.True);
        Eventually(() => State<string>("pen") == "line", "and the next");
    }

    [Test]
    public void Quitting_cleans_up_and_lets_another_copy_start()
    {
        Start();
        _cursorRepairs = 0;
        Quit();
        Assert.That(File.Exists(StateFile.FilePath), Is.False);
        Assert.That(_cursorRepairs, Is.GreaterThan(0), "the cursor is given back");
        using var next = SingleInstance.TryClaim(_name, OldName);
        Assert.That(next, Is.Not.Null);
    }

    [Test]
    public void Reloading_reads_the_picture_of_the_hand_in_use_again()
    {
        var picture = Path.Combine(PointerStyles.CustomDirectory, "mine.png");
        ReloadTests.SaveHand(picture, Color.Red);
        PointerStyles.Reload();
        try
        {
            Settings.Update(s => s.Style = "custom-mine");
            Start();
            Eventually(() => State<string>("style") == "custom-mine", "the custom hand is in use");

            File.WriteAllText(picture, "not a picture");
            _trayApp!.Invoker.Invoke(_trayApp.ReloadPointers);
            Eventually(() => State<string>("style") == PointerStyles.LaserId, "it noticed that the picture is no good now");

            ReloadTests.SaveHand(picture, Color.Blue);
            _trayApp.Invoker.Invoke(_trayApp.ReloadPointers);
            Eventually(() => State<string>("style") == "custom-mine", "and that it has been repaired");
        }
        finally
        {
            if (_app is { IsAlive: true }) Quit();
            File.Delete(picture);
            PointerStyles.Reload();
        }
    }

    /// <see cref="CrashTests"/> checks that it also turns the pointer off.
    [Test]
    public void An_error_on_the_ui_thread_gives_the_cursor_back_and_tinyhands_carries_on()
    {
        Start();
        _cursorRepairs = 0;
        _trayApp!.Invoker.BeginInvoke(() => throw new InvalidOperationException("planted"));
        Eventually(() => _cursorRepairs > 0, "the cursor is given back");
        Assert.That(Send("pen/highlighter"), Is.True);
        Eventually(() => State<string>("pen") == "highlighter", "it still takes commands");
    }

    [Test]
    public void A_crash_gives_the_cursor_back_and_is_logged()
    {
        Log.Enabled = true;
        try
        {
            Program.Crash(new InvalidOperationException("planted"));
        }
        finally
        {
            Log.Enabled = false;
        }
        Assert.That(_cursorRepairs, Is.EqualTo(1));
        Assert.That(File.ReadAllText(InAppFolder("tinyhands.log")), Does.Contain("planted"));
    }
}

/// Starts the real TinyHands.exe while the tests hold its place, as if another copy were running. One of the
/// end-to-end tests, because it uses the real names, so TinyHands has to be closed.
[Category("EndToEnd")]
public class SecondLaunchTests
{
    private readonly System.Collections.Concurrent.BlockingCollection<string> _received = [];
    private SingleInstance? _claim;

    [OneTimeSetUp]
    public void OnlyWhenAsked()
    {
        if (Environment.GetEnvironmentVariable("TINYHANDS_E2E_TESTS") != "1")
            Assert.Ignore("needs TinyHands closed; set TINYHANDS_E2E_TESTS=1 to run");
        _claim = SingleInstance.TryClaim();
        if (_claim == null) Assert.Fail("Quit TinyHands first.");
        _claim!.Listen(_received.Add);
    }

    [OneTimeTearDown]
    public void LetOthersStart() => _claim?.Dispose();

    [TestCase("tinyhands://style/robot", "tinyhands://style/robot")]
    [TestCase(null, "hello")]
    public void Passes_its_command_on_and_leaves_the_cursor_alone(string? argument, string expected)
    {
        CursorHider.Hide(); // as while the pointer is on
        try
        {
            var exe = Path.Combine(AppContext.BaseDirectory, "TinyHands.exe");
            using var second = Process.Start(exe, argument == null ? [] : [argument]);
            try
            {
                Assert.That(second.WaitForExit(15000), Is.True, "it left");
            }
            finally
            {
                if (!second.HasExited) second.Kill();
            }
            Assert.That(second.ExitCode, Is.Zero);
            Assert.That(_received.TryTake(out var line, 5000) ? line : null, Is.EqualTo(expected));
            Assert.That(ArrowIsVisible(), Is.False, "the cursor is still hidden");
        }
        finally
        {
            CursorHider.Show();
        }
    }
}
