namespace TinyHands.Tests;

public class OptionsTests : AppFolderTests
{
    /// The on/off settings that are not options: a choice in a list, and what TinyHands remembers for itself.
    private static readonly string[] NotOptions = [nameof(Settings.Highlighter), nameof(Settings.HintShown)];

    [Test]
    public void Every_on_off_setting_has_one_option()
    {
        var switched = Options.ForPointer.Concat(Options.ForSound).Concat(Options.ForUse)
            .SelectMany(option => TestSetup.SwitchesChangedBy(() => option.Set(!option.IsOn())));
        var settings = typeof(Settings).GetProperties().Where(p => p.PropertyType == typeof(bool)).Select(p => p.Name);
        Assert.That(switched, Is.EquivalentTo(settings.Except(NotOptions)));
    }

    [Test]
    public void An_option_shows_and_saves_its_setting()
    {
        var shadow = Options.ForPointer[0];
        Assert.That(shadow.IsOn(), Is.True);
        shadow.Set(false);
        Settings.Load();
        Assert.That(shadow.IsOn(), Is.False);
    }
}
