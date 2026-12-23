using System.Reflection;

namespace TinyHands.Tests;

public class SettingsSavingTests : AppFolderTests
{
    private static IEnumerable<PropertyInfo> SavedProperties =>
        typeof(Settings).GetProperties(BindingFlags.Public | BindingFlags.Instance);

    /// A valid value that differs from the default. Fails for a new kind of setting, so it gets added here.
    private static object Different(PropertyInfo p, Settings from) => p.GetValue(from) switch
    {
        bool on => !on,
        double when p.Name == nameof(Settings.PointerSize) => 0.21,
        double seconds => seconds + 7,
        string when p.Name == nameof(Settings.TapSound) => "quack",
        string text => text + "-changed",
        List<string> => new List<string> { "robot", "laser" },
        var other => throw new NotSupportedException($"{p.Name}: add a test value for {other?.GetType()}"),
    };

    [Test]
    public void Every_setting_survives_a_restart()
    {
        var changed = new Settings();
        foreach (var p in SavedProperties) p.SetValue(changed, Different(p, changed));
        Settings.Current = changed;
        Settings.Save();

        TestSetup.Reset(); // the app closes, and starts again
        Settings.Load();

        Assert.Multiple(() =>
        {
            Assert.That(Settings.Current, Is.Not.SameAs(changed));
            foreach (var p in SavedProperties) Assert.That(p.GetValue(Settings.Current), Is.EqualTo(p.GetValue(changed)), p.Name);
        });
    }

    [Test]
    public void The_first_save_creates_the_folder()
    {
        Assert.That(Directory.Exists(Settings.Directory), Is.False);
        Settings.Save();
        Assert.That(File.Exists(InAppFolder("settings.json")), Is.True);
    }

    [Test]
    public void Update_changes_saves_and_then_tells_the_app()
    {
        string? savedWhenTold = null;
        void OnChanged() => savedWhenTold = File.ReadAllText(InAppFolder("settings.json"));
        Settings.Changed += OnChanged;
        try
        {
            Settings.Update(s => s.Style = "robot");
        }
        finally
        {
            Settings.Changed -= OnChanged;
        }
        Assert.That(Settings.Current.Style, Is.EqualTo("robot"));
        Assert.That(savedWhenTold, Does.Contain("robot"), "already on disk when the app hears about it");
    }

    [Test]
    public void A_shorter_file_leaves_nothing_of_the_longer_one()
    {
        Settings.Update(s => s.Pinned = [.. Enumerable.Range(0, 60).Select(i => $"hand-{i}")]);
        Settings.Update(s => s.Pinned = ["robot"]);
        Settings.Load();
        Assert.That(Settings.Current.Pinned, Is.EqualTo(new[] { "robot" }));
    }

    [Test]
    public void A_save_cut_short_leaves_the_last_good_settings()
    {
        Settings.Update(s => s.Style = "robot");
        File.WriteAllText(InAppFolder("settings.json.new"), "{ \"Style\": \"co"); // as a power cut leaves it
        Settings.Load();
        Assert.That(Settings.Current.Style, Is.EqualTo("robot"));

        Settings.Update(s => s.Style = "coral");
        Settings.Load();
        Assert.That(Settings.Current.Style, Is.EqualTo("coral"), "and the next save works");
        Assert.That(Directory.GetFiles(Settings.Directory).Select(Path.GetFileName), Is.EqualTo(new[] { "settings.json" }), "nothing left behind");
    }

    [Test]
    public void Damaged_settings_are_kept_when_new_ones_are_saved()
    {
        const string damaged = "{ \"Style\": \"robot\", \"Pinned\": [";
        Directory.CreateDirectory(Settings.Directory);
        File.WriteAllText(InAppFolder("settings.json"), damaged);
        Settings.Load();
        Settings.Update(s => s.HintShown = true);
        Assert.That(File.ReadAllText(InAppFolder("settings.damaged.json")), Is.EqualTo(damaged));
    }

    /// A virus scanner or a backup, say.
    [Test]
    public void A_save_is_not_lost_while_another_program_reads_the_file()
    {
        Settings.Save();
        var reader = new FileStream(InAppFolder("settings.json"), FileMode.Open, FileAccess.Read, FileShare.Read);
        var closing = Task.Run(() =>
        {
            Thread.Sleep(30);
            reader.Dispose();
        });
        Settings.Update(s => s.Style = "robot");
        closing.Wait();
        Settings.Load();
        Assert.That(Settings.Current.Style, Is.EqualTo("robot"));
    }

    [Test]
    public void A_failed_save_keeps_the_change_and_does_not_crash()
    {
        BlockTheFolder();
        Assert.DoesNotThrow(() => Settings.Update(s => s.Style = "robot"));
        Assert.That(Settings.Current.Style, Is.EqualTo("robot"));
    }
}
