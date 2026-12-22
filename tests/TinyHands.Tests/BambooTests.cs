namespace TinyHands.Tests;

public class BambooTests
{
    /// The cane's width at each row, counting pixels that are at least half solid.
    private static int[] Widths(Bitmap cane) =>
        Enumerable.Range(0, cane.Height).Select(y => Enumerable.Range(0, cane.Width).Count(x => cane.GetPixel(x, y).A >= 128)).ToArray();

    [Test]
    public void It_is_solid_below_its_rounded_top_and_fits_its_picture()
    {
        using var cane = Bamboo.Draw(40, 800);
        var widths = Widths(cane);
        Assert.That(widths.Skip(10).Min(), Is.GreaterThanOrEqualTo(36));
        Assert.That(widths.Max(), Is.LessThan(cane.Width));
    }

    [Test]
    public void It_has_joints_that_stick_out()
    {
        using var cane = Bamboo.Draw(40, 800);
        var widths = Widths(cane);
        int joints = Enumerable.Range(1, widths.Length - 1).Count(y => widths[y] >= 41 && widths[y - 1] < 41);
        Assert.That(joints, Is.InRange(3, 5));
    }

    [Test]
    public void A_longer_cane_only_adds_to_the_bottom_so_joints_never_slide()
    {
        using var shorter = Bamboo.Draw(40, 300);
        using var longer = Bamboo.Draw(40, 900);
        for (int y = 0; y < shorter.Height; y++)
            for (int x = 0; x < shorter.Width; x++)
                Assert.That(longer.GetPixel(x, y), Is.EqualTo(shorter.GetPixel(x, y)));
    }

    [Test]
    public void The_option_switches_between_bamboo_and_the_pictures_own_stick()
    {
        var hand = PointerStyles.Find(PointerStyles.ClassicId)!;
        TestSetup.Reset().BambooHandle = true;
        using var bamboo = Overlay.RenderFrame(hand, 1280, 720, new PointF(500, 200));
        TestSetup.Reset().BambooHandle = false;
        using var original = Overlay.RenderFrame(hand, 1280, 720, new PointF(500, 200));
        int differ = 0;
        for (int y = 0; y < 720; y += 2)
            for (int x = 0; x < 1280; x += 2)
                if (bamboo.GetPixel(x, y) != original.GetPixel(x, y)) differ++;
        Assert.That(differ, Is.GreaterThan(500));
    }

    [Test]
    public void It_is_golden_lit_from_the_left_and_shaded_under_the_cuff()
    {
        using var cane = Bamboo.Draw(40, 800);
        double Brightness(int x0, int x1, int y0, int y1) => (
            from x in Enumerable.Range(x0, x1 - x0) from y in Enumerable.Range(y0, y1 - y0) select (double)cane.GetPixel(x, y).GetBrightness()).Average();
        int middle = cane.Width / 2;
        var c = cane.GetPixel(middle, 400);
        Assert.Multiple(() =>
        {
            Assert.That(c.R > c.G && c.G > c.B && c.A == 255, Is.True, $"golden and solid, was {c}");
            Assert.That(Brightness(middle - 10, middle, 100, 700), Is.GreaterThan(Brightness(middle + 8, middle + 18, 100, 700) + 0.05), "lit from the left");
            Assert.That(Brightness(middle - 5, middle + 5, 1, 5), Is.LessThan(Brightness(middle - 5, middle + 5, 30, 60) - 0.05), "darker where it enters the cuff");
        });
    }
}
