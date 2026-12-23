namespace TinyHands.Tests;

public class LineThicknessesTests : AppFolderTests
{
    private static readonly PointerStyle Laser = PointerStyles.Find("laser")!;

    private static InkPen Pen(bool ctrl = false, bool shift = false) => Overlay.PenFor(Laser, 1080, ctrl, shift);

    [TestCase("thin", 3.56f)]
    [TestCase("medium", 5.94f)]
    [TestCase("thick", 11.88f)]
    public void Lines_are_drawn_in_the_chosen_thickness(string id, float width)
    {
        Settings.Current.LineThickness = id;
        Assert.That(Pen().Width, Is.EqualTo(width).Within(0.01f));
        Assert.That(Pen(ctrl: true).Width, Is.EqualTo(Pen().Width), "with an arrowhead");
    }

    [Test]
    public void Lines_are_medium_until_a_thickness_is_chosen() =>
        Assert.That(Settings.Current.ChosenThickness().Id, Is.EqualTo("medium"));

    [Test]
    public void A_thin_line_on_a_small_screen_can_still_be_seen()
    {
        Settings.Current.LineThickness = "thin";
        Assert.That(Overlay.PenFor(Laser, 600, ctrl: false, shift: false).Width, Is.EqualTo(Tuning.InkMinWidth));
    }

    [Test]
    public void The_highlighter_is_always_as_wide()
    {
        float before = Pen(shift: true).Width;
        Settings.Current.LineThickness = "thick";
        Assert.That(Pen(shift: true).Highlighter, Is.True);
        Assert.That(Pen(shift: true).Width, Is.EqualTo(before));
        Assert.That(Pen().Width, Is.LessThan(before), "even a thick line is narrower");
    }

    [TestCase("THICK", "thick")]
    [TestCase("no such thickness", "medium")]
    [TestCase("", "medium")]
    public void A_hand_edited_thickness_is_understood_or_medium(string saved, string used)
    {
        Settings.Current.LineThickness = saved;
        Assert.That(Settings.Current.ChosenThickness().Id, Is.EqualTo(used));
    }

    [Test]
    public void Every_thickness_is_different_from_thin_to_thick()
    {
        Assert.That(LineThicknesses.All.Select(t => t.Id), Is.Unique);
        Assert.That(LineThicknesses.All.Select(t => t.Title), Is.Unique);
        Assert.That(LineThicknesses.All.Select(t => t.Scale), Is.Unique.And.Ordered);
    }
}
