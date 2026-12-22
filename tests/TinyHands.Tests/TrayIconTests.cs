namespace TinyHands.Tests;

public class TrayIconTests
{
    /// The part of the icon that is actually drawn.
    private static Rectangle Drawn(Bitmap icon)
    {
        var drawn = Rectangle.Empty;
        for (int y = 0; y < icon.Height; y++)
        {
            for (int x = 0; x < icon.Width; x++)
            {
                if (icon.GetPixel(x, y).A < 100) continue;
                var pixel = new Rectangle(x, y, 1, 1);
                drawn = drawn.IsEmpty ? pixel : Rectangle.Union(drawn, pixel);
            }
        }
        return drawn;
    }

    [Test]
    public void The_hand_fills_the_icon([Values(16, 20, 24, 32)] int size, [Values] bool on)
    {
        using var icon = TrayIcon.Draw(on, lightTaskbar: false, size);
        var drawn = Drawn(icon);
        Assert.That(drawn.Height, Is.GreaterThanOrEqualTo(size - 1));
        Assert.That(drawn.Width, Is.GreaterThanOrEqualTo(size * 0.7));
    }

    [Test]
    public void The_off_icon_contrasts_with_the_taskbar([Values] bool light)
    {
        using var icon = TrayIcon.Draw(on: false, light, 16);
        float palm = icon.GetPixel(9, 10).GetBrightness();
        Assert.That(palm, light ? Is.LessThan(0.2f) : Is.GreaterThan(0.8f));
    }
}
