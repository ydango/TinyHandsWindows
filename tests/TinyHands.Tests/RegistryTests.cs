using Microsoft.Win32;

namespace TinyHands.Tests;

/// What TinyHands writes to the registry, under a key of the tests' own.
public class RegistryTests
{
    private const string Exe = @"C:\Some folder\TinyHands.exe";
    private const string Root = @"Software\TinyHands.Tests";
    private string _key = null!;
    private string _realRunKey = null!;

    [SetUp]
    public void UseOwnKey()
    {
        _key = $@"{Root}\{Guid.NewGuid():N}";
        _realRunKey = Settings.RunKey;
        Settings.RunKey = _key;
    }

    [TearDown]
    public void RemoveOwnKey()
    {
        Settings.RunKey = _realRunKey;
        Registry.CurrentUser.DeleteSubKeyTree(_key, throwOnMissingSubKey: false);
        using var root = Registry.CurrentUser.OpenSubKey(Root);
        if (root is { SubKeyCount: 0 }) Registry.CurrentUser.DeleteSubKey(Root);
    }

    private object? Read(string subKey, string? name)
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"{_key}\{subKey}".TrimEnd('\\'));
        return key?.GetValue(name);
    }

    [Test]
    public void The_real_key_is_the_one_windows_reads()
    {
        Assert.That(_realRunKey, Is.EqualTo(@"Software\Microsoft\Windows\CurrentVersion\Run"));
    }

    [Test]
    public void Start_with_windows_is_off_until_it_is_turned_on()
    {
        Assert.That(Settings.LaunchAtLogin, Is.False);
    }

    [Test]
    public void Start_with_windows_runs_this_exe()
    {
        Settings.LaunchAtLogin = true;
        Assert.That(Settings.LaunchAtLogin, Is.True);
        // Quoted: without quotes, Windows would stop at the first space in the path.
        Assert.That(Read("", "TinyHands"), Is.EqualTo($"\"{Environment.ProcessPath}\""));
    }

    [Test]
    public void Turning_start_with_windows_off_leaves_other_programs_alone()
    {
        using (var key = Registry.CurrentUser.CreateSubKey(_key)) key.SetValue("Another app", "other.exe");
        Settings.LaunchAtLogin = true;
        Settings.LaunchAtLogin = false;
        Assert.That(Settings.LaunchAtLogin, Is.False);
        Assert.That(Read("", "TinyHands"), Is.Null);
        Assert.That(Read("", "Another app"), Is.EqualTo("other.exe"));
        Assert.DoesNotThrow(() => Settings.LaunchAtLogin = false, "already off");
    }

    [Test]
    public void Links_open_this_exe_and_pass_the_link_on()
    {
        UrlScheme.Register(_key, Exe);
        Assert.Multiple(() =>
        {
            Assert.That(Read(@"shell\open\command", null), Is.EqualTo($"\"{Exe}\" \"%1\""));
            Assert.That(Read("", "URL Protocol"), Is.EqualTo(""), "this value is what makes it a kind of link");
            Assert.That(Read("", null), Is.EqualTo("URL:TinyHands"));
            Assert.That(Read("DefaultIcon", null), Is.EqualTo($"\"{Exe}\",0"));
        });
    }

    [Test]
    public void Links_follow_tinyhands_to_a_new_folder()
    {
        UrlScheme.Register(_key, @"C:\Old\TinyHands.exe");
        UrlScheme.Register(_key, Exe);
        Assert.That(Read(@"shell\open\command", null), Is.EqualTo($"\"{Exe}\" \"%1\""));
        Assert.That(Read("DefaultIcon", null), Is.EqualTo($"\"{Exe}\",0"));
    }
}
