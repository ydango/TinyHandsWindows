namespace TinyHands.Tests;

[Apartment(ApartmentState.STA)]
public class HelpWindowTests
{
    [Test]
    public void Fits_its_text_and_closes_with_ok_enter_or_esc()
    {
        using var window = new HelpWindow();
        var ok = (Button)window.Controls.Find("OK", searchAllChildren: true).Single();
        Assert.That(window.AcceptButton, Is.SameAs(ok));
        Assert.That(window.CancelButton, Is.SameAs(ok));
        var text = window.Controls[0].Controls.OfType<Label>().Single();
        Assert.That(text.Bottom, Is.LessThan(ok.Top + 1));
        Assert.That(window.Controls[0].ClientRectangle.Contains(ok.Bounds), Is.True, "nothing is cut off");
    }
}
