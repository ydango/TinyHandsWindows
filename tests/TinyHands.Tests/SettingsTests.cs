namespace TinyHands.Tests;

public class SettingsTests : TempFolderTests
{
    private string File(string json)
    {
        var path = Path.Combine(Dir, "settings.json");
        System.IO.File.WriteAllText(path, json);
        return path;
    }

    [Test]
    public void Missing_file_gives_defaults()
    {
        var s = Settings.LoadFrom(Path.Combine(Dir, "nope.json"));
        Assert.That(s.PointerSize, Is.EqualTo(0.13));
        Assert.That(s.Style, Is.EqualTo("lavender"));
        Assert.That(s.AltClicksThrough, Is.True);
        Assert.That(s.HandAsMouse, Is.False);
        Assert.That(s.Pinned, Is.Not.Empty);
    }

    [TestCase("")]
    [TestCase("{")]
    [TestCase("not json at all")]
    [TestCase("[1,2,3]")]
    [TestCase("null")]
    [TestCase("{\"PointerSize\": \"big\"}")]
    public void Unreadable_file_gives_defaults_instead_of_crashing(string json)
    {
        var s = Settings.LoadFrom(File(json));
        Assert.That(s.PointerSize, Is.EqualTo(0.13));
        Assert.That(s.Style, Is.EqualTo("lavender"));
    }

    [Test]
    public void Saved_values_are_read_back()
    {
        var s = Settings.LoadFrom(File("""{"PointerSize":0.2,"Style":"robot","FadeSeconds":7,"AltClicksThrough":false,"Pinned":["robot","laser"]}"""));
        Assert.That(s.PointerSize, Is.EqualTo(0.2));
        Assert.That(s.Style, Is.EqualTo("robot"));
        Assert.That(s.FadeSeconds, Is.EqualTo(7));
        Assert.That(s.AltClicksThrough, Is.False);
        Assert.That(s.Pinned, Is.EqualTo(new[] { "robot", "laser" }));
    }

    [TestCase(5.0, 0.3)]
    [TestCase(0.0, 0.06)]
    [TestCase(-1.0, 0.06)]
    public void Pointer_size_is_kept_in_range(double saved, double expected)
    {
        var s = Settings.LoadFrom(File($$"""{"PointerSize":{{saved.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}"""));
        Assert.That(s.PointerSize, Is.EqualTo(expected));
    }

    [Test]
    public void Fade_time_is_kept_in_range()
    {
        Assert.That(Settings.LoadFrom(File("""{"FadeSeconds":-5}""")).FadeSeconds, Is.Zero);
        Assert.That(Settings.LoadFrom(File("""{"FadeSeconds":1e9}""")).FadeSeconds, Is.EqualTo(600));
    }

    [Test]
    public void Nulls_are_replaced_with_defaults()
    {
        var s = Settings.LoadFrom(File("""{"Style":null,"TapSound":null,"InkColor":null,"LineThickness":null,"Pinned":null}"""));
        Assert.That(s.Style, Is.EqualTo("lavender"));
        Assert.That(s.TapSound, Is.EqualTo("thock"));
        Assert.That(s.InkColor, Is.EqualTo("pointer"));
        Assert.That(s.LineThickness, Is.EqualTo("medium"));
        Assert.That(s.Pinned, Is.Not.Null);
    }

    [TestCase("quack", "quack")]
    [TestCase("none of them", "thock")]
    [TestCase(@"x\\..\\..\\..\\hands\\mine", "thock")] // would reach a .wav outside the sounds folder
    public void Only_a_tap_sound_from_the_list_is_kept(string saved, string expected) =>
        Assert.That(Settings.LoadFrom(File($$"""{"TapSound":"{{saved}}"}""")).TapSound, Is.EqualTo(expected));

    [Test]
    public void A_huge_pinned_list_is_cut_down()
    {
        var ids = string.Join(",", Enumerable.Range(0, 1000).Select(i => $"\"h{i}\""));
        Assert.That(Settings.LoadFrom(File($$"""{"Pinned":[{{ids}}]}""")).Pinned, Has.Count.EqualTo(64));
    }

    [Test]
    public void Unknown_fields_are_ignored()
    {
        var s = Settings.LoadFrom(File("""{"Style":"robot","SomethingNew":42}"""));
        Assert.That(s.Style, Is.EqualTo("robot"));
    }
}
