namespace TinyHand.Tests;

public class InkTests
{
    private static Ink Stroke(long endAt, params (float x, float y)[] points)
    {
        var ink = new Ink();
        ink.Begin(new PointF(points[0].x, points[0].y), 4);
        foreach (var (x, y) in points.Skip(1)) ink.Extend(new PointF(x, y), arrow: false);
        ink.End(endAt);
        return ink;
    }

    [Test]
    public void A_stroke_stays_until_the_fade_delay_then_fades_out()
    {
        TestSetup.Reset().FadeSeconds = 3;
        var ink = Stroke(1000, (10, 10), (50, 50), (90, 20));
        Assert.That(ink.IsFading, Is.True);

        Assert.That(ink.Tick(1000 + 2999).IsEmpty, Is.True, "still waiting");
        Assert.That(ink.Count, Is.EqualTo(1));

        Assert.That(ink.Tick(1000 + 3300).IsEmpty, Is.False, "fading: needs a repaint");
        Assert.That(ink.Count, Is.EqualTo(1));

        Assert.That(ink.Tick(1000 + 3600).IsEmpty, Is.False, "gone: its area is repainted one last time");
        Assert.That(ink.Count, Is.Zero);
        Assert.That(ink.Tick(1000 + 9999).IsEmpty, Is.True);
    }

    [Test]
    public void Fade_off_keeps_strokes_until_cleared()
    {
        TestSetup.Reset().FadeSeconds = 0;
        var ink = Stroke(0, (10, 10), (50, 50));
        Assert.That(ink.IsFading, Is.False);
        Assert.That(ink.Tick(long.MaxValue / 2).IsEmpty, Is.True);
        Assert.That(ink.Count, Is.EqualTo(1));
    }

    [Test]
    public void A_stroke_still_being_drawn_never_fades()
    {
        TestSetup.Reset().FadeSeconds = 1;
        var ink = new Ink();
        ink.Begin(new PointF(0, 0), 4);
        ink.Extend(new PointF(40, 40), false);
        Assert.That(ink.IsDrawing, Is.True);
        Assert.That(ink.Tick(1_000_000).IsEmpty, Is.True);
        Assert.That(ink.Count, Is.EqualTo(1));
    }

    [Test]
    public void Extend_reports_an_area_covering_old_and_new_points()
    {
        var ink = new Ink();
        ink.Begin(new PointF(100, 100), 4);
        var area = ink.Extend(new PointF(300, 250), false);
        Assert.That(area.Contains(100, 100), Is.True);
        Assert.That(area.Contains(300, 250), Is.True);
    }

    [Test]
    public void Turning_on_the_arrow_grows_the_repaint_area()
    {
        var ink = new Ink();
        ink.Begin(new PointF(100, 100), 4);
        var plain = ink.Extend(new PointF(300, 100), false);
        var withArrow = ink.SetArrow(true);
        Assert.That(withArrow.IsEmpty, Is.False);
        Assert.That(withArrow.Height, Is.GreaterThan(plain.Height));
        Assert.That(ink.SetArrow(true).IsEmpty, Is.True, "no change, nothing to repaint");
    }

    [Test]
    public void Extending_without_a_stroke_does_nothing()
    {
        var ink = new Ink();
        Assert.That(ink.Extend(new PointF(1, 1), false).IsEmpty, Is.True);
        Assert.That(ink.SetArrow(true).IsEmpty, Is.True);
        ink.End(0);
        Assert.That(ink.Count, Is.Zero);
    }

    [Test]
    public void Clear_removes_everything_and_reports_where()
    {
        TestSetup.Reset().FadeSeconds = 0;
        var ink = Stroke(0, (10, 10), (50, 50));
        ink.Begin(new PointF(500, 400), 4);
        ink.Extend(new PointF(600, 450), false);
        var area = ink.Clear();
        Assert.That(ink.Count, Is.Zero);
        Assert.That(ink.IsDrawing, Is.False);
        Assert.That(area.Contains(10, 10), Is.True);
        Assert.That(area.Contains(600, 450), Is.True);
    }

    [Test]
    public void Drawing_paints_pixels_inside_the_reported_area_only()
    {
        TestSetup.Reset().FadeSeconds = 0;
        var ink = new Ink { Color = Color.Red };
        ink.Begin(new PointF(40, 60), 6);
        RectangleF area = RectangleF.Empty;
        for (int i = 1; i <= 20; i++) area = RectangleF.Union(area, ink.Extend(new PointF(40 + i * 8, 60 + i * 3), arrow: true));

        using var bmp = new Bitmap(320, 200, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            ink.Draw(g, new RectangleF(0, 0, 320, 200));
        }
        var box = Rectangle.Inflate(Rectangle.Round(area), 2, 2);
        int painted = 0;
        for (int y = 0; y < bmp.Height; y++)
            for (int x = 0; x < bmp.Width; x++)
                if (bmp.GetPixel(x, y).A > 0)
                {
                    painted++;
                    Assert.That(box.Contains(x, y), Is.True, $"pixel ({x},{y}) is outside the repaint area {box}");
                }
        Assert.That(painted, Is.GreaterThan(200));
    }
}
