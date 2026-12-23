namespace TinyHands.Tests;

public class InkColorsTests : AppFolderTests
{
    private static readonly PointerStyle Laser = PointerStyles.Find("laser")!;
    private static readonly PointerStyle Classic = PointerStyles.Find("classic")!;

    [Test]
    public void Lines_match_the_pointer_until_a_color_is_chosen()
    {
        Assert.That(Settings.Current.ChosenInk().For(Laser), Is.EqualTo(Laser.Ink));
        Assert.That(Settings.Current.ChosenInk().For(Classic), Is.EqualTo(Classic.Ink));
        Assert.That(Laser.Ink, Is.Not.EqualTo(Classic.Ink));
    }

    [Test]
    public void A_chosen_color_is_the_same_for_every_pointer()
    {
        Settings.Current.InkColor = "white";
        Assert.That(Settings.Current.ChosenInk().For(Laser).ToArgb(), Is.EqualTo(Color.White.ToArgb()));
        Assert.That(Settings.Current.ChosenInk().For(Classic).ToArgb(), Is.EqualTo(Color.White.ToArgb()));
    }

    [TestCase("BLUE", "blue")]
    [TestCase("no such color", "pointer")]
    [TestCase("", "pointer")]
    public void A_hand_edited_color_is_understood_or_matches_the_pointer(string saved, string used)
    {
        Settings.Current.InkColor = saved;
        Assert.That(Settings.Current.ChosenInk().Id, Is.EqualTo(used));
    }

    [Test]
    public void Every_color_is_different()
    {
        Assert.That(InkColors.All.Select(c => c.Id), Is.Unique);
        Assert.That(InkColors.All.Select(c => c.Title), Is.Unique);
        Assert.That(InkColors.All.Select(c => c.Fixed?.ToArgb()), Is.Unique);
    }

    [Test]
    public void Lines_are_drawn_in_the_chosen_color_and_the_highlighter_stays_yellow()
    {
        Settings.Current.InkColor = "green";
        var line = Overlay.PenFor(Laser, 1080, ctrl: false, shift: false);
        var arrow = Overlay.PenFor(Laser, 1080, ctrl: true, shift: false);
        var borrowed = Overlay.PenFor(Laser, 1080, ctrl: false, shift: true);
        Assert.Multiple(() =>
        {
            Assert.That(line.Color, Is.EqualTo(InkColors.Find("green")!.Fixed));
            Assert.That(line.Highlighter, Is.False);
            Assert.That(arrow, Is.EqualTo(line with { Arrow = true }));
            Assert.That(borrowed.Highlighter, Is.True);
            Assert.That(borrowed.Color, Is.EqualTo(Tuning.HighlighterColor));
        });
    }

    [Test]
    public void With_the_highlighter_on_shift_borrows_the_chosen_color()
    {
        Settings.Current.InkColor = "green";
        Settings.Current.Highlighter = true;
        Assert.That(Overlay.PenFor(Laser, 1080, ctrl: false, shift: false).Highlighter, Is.True);
        Assert.That(Overlay.PenFor(Laser, 1080, ctrl: false, shift: true).Color, Is.EqualTo(InkColors.Find("green")!.Fixed));
    }

    [Test]
    public void Picking_a_color_puts_the_highlighter_away()
    {
        Settings.Current.Highlighter = true;
        TrayApp.PickInk(InkColors.Find("green")!);
        Assert.That(Settings.Current.InkColor, Is.EqualTo("green"));
        Assert.That(Settings.Current.Highlighter, Is.False);
    }
}
