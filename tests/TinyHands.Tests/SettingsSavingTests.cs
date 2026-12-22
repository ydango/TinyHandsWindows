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
    public void A_failed_save_keeps_the_change_and_does_not_crash()
    {
        BlockTheFolder();
        Assert.DoesNotThrow(() => Settings.Update(s => s.Style = "robot"));
        Assert.That(Settings.Current.Style, Is.EqualTo("robot"));
    }
}
