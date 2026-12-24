using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace TinyHands.Tests;

/// Draws strokes offscreen and checks the pixels: arrowheads, curves, shadow and fading.
public class InkDrawingTests
{
    private const float Width = 6;

    private static Ink Stroke(bool arrow, params PointF[] points)
    {
        var ink = new Ink { Color = Color.Red };
        ink.Begin(points[0], Width);
        foreach (var p in points.Skip(1)) ink.Extend(p, arrow);
        return ink;
    }

    private static Bitmap Paint(Ink ink, RectangleF? clip = null)
    {
        var bmp = new Bitmap(300, 300, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        ink.Draw(g, clip ?? new RectangleF(0, 0, 300, 300));
        return bmp;
    }

    /// Solid ink, as opposed to its faint shadow or nothing.
    private static bool Inked(Bitmap bmp, double x, double y) => bmp.GetPixel((int)Math.Round(x), (int)Math.Round(y)) is { A: > 128, R: > 128 };

    [TestCase(1, 0)]
    [TestCase(-1, 0)]
    [TestCase(0, 1)]
    [TestCase(0, -1)]
    public void The_arrowhead_is_at_the_end_and_points_the_way_the_stroke_went(int dx, int dy)
    {
        var end = new PointF(150 + dx * 80, 150 + dy * 80);
        using var bmp = Paint(Stroke(arrow: true, new PointF(150 - dx * 80, 150 - dy * 80), new PointF(150, 150), end));

        // Two barbs, back from the tip and out to either side.
        double size = Width * Tuning.ArrowHeadScale, back = Math.Cos(Math.PI / 7) * size, side = Math.Sin(Math.PI / 7) * size;
        Assert.Multiple(() =>
        {
            Assert.That(Inked(bmp, end.X - dx * back - dy * side, end.Y - dy * back + dx * side), Is.True, "one barb");
            Assert.That(Inked(bmp, end.X - dx * back + dy * side, end.Y - dy * back - dx * side), Is.True, "the other barb");
            Assert.That(Inked(bmp, end.X + dx * 8, end.Y + dy * 8), Is.False, "nothing past the tip");
            Assert.That(Inked(bmp, 150 + dy * side, 150 + dx * side), Is.False, "the rest of the line is plain");
        });
    }

    [Test]
    public void Without_ctrl_there_is_no_arrowhead()
    {
        using var bmp = Paint(Stroke(arrow: false, new PointF(70, 150), new PointF(230, 150)));
        Assert.That(Inked(bmp, 230 - 17, 150 - 8) || Inked(bmp, 230 - 17, 150 + 8), Is.False);
        Assert.That(Inked(bmp, 229, 150), Is.True, "but the line reaches its end");
    }

    [Test]
    public void A_wobble_at_the_very_end_does_not_twist_the_arrowhead()
    {
        using var bmp = Paint(Stroke(arrow: true, new PointF(50, 150), new PointF(200, 150), new PointF(203, 154)));
        Assert.That(Inked(bmp, 203 - 17, 154 - 8), Is.True);
        Assert.That(Inked(bmp, 203 - 17, 154 + 8), Is.True);
    }

    [Test]
    public void A_short_stroke_gets_a_small_arrowhead()
    {
        using var bmp = Paint(Stroke(arrow: true, new PointF(150, 150), new PointF(160, 150)));
        Assert.That(Inked(bmp, 160 - 6, 150 - 5), Is.True, "it has one");
        Assert.That(Enumerable.Range(100, 100).Any(y => Inked(bmp, 144, y)), Is.False, "no longer than the stroke");
    }

    [Test]
    public void A_thin_line_still_gets_a_visible_arrowhead()
    {
        var ink = new Ink { Color = Color.Red };
        ink.Begin(new PointF(50, 150), 3);
        ink.Extend(new PointF(250, 150), arrow: true);
        using var bmp = Paint(ink);
        double back = Math.Cos(Math.PI / 7) * Tuning.ArrowHeadMin, side = Math.Sin(Math.PI / 7) * Tuning.ArrowHeadMin;
        Assert.That(Inked(bmp, 250 - back, 150 - side), Is.True);
    }

    [Test]
    public void Corners_are_rounded_and_both_ends_are_kept()
    {
        using var bmp = Paint(Stroke(arrow: false, new PointF(50, 50), new PointF(150, 50), new PointF(150, 150)));
        Assert.Multiple(() =>
        {
            foreach (var (x, y) in new[] { (50.0, 50.0), (75, 50), (99, 50), (137.5, 62.5), (150, 101), (150, 125), (150, 149) })
                Assert.That(Inked(bmp, x, y), Is.True, $"on the line at {x},{y}");
            Assert.That(Inked(bmp, 150, 50), Is.False, "the corner itself is cut");
            Assert.That(Inked(bmp, 100, 100), Is.False);
        });
    }

    private static Ink Box(params PointF[] corners)
    {
        var ink = new Ink { Color = Color.Red };
        ink.Begin(corners[0], Width, rectangle: true);
        foreach (var p in corners.Skip(1)) ink.Extend(p, arrow: true);
        return ink;
    }

    [TestCase(80, 100, 220, 200)]
    [TestCase(220, 200, 80, 100)]
    [TestCase(220, 100, 80, 200)]
    public void A_rectangle_goes_from_corner_to_corner_whichever_way_it_is_dragged(int fromX, int fromY, int toX, int toY)
    {
        using var bmp = Paint(Box(new PointF(fromX, fromY), new PointF(150, 280), new PointF(toX, toY)));
        Assert.Multiple(() =>
        {
            foreach (var (x, y) in new[] { (80, 100), (220, 100), (80, 200), (220, 200), (150, 100), (150, 200), (80, 150), (220, 150) })
                Assert.That(Inked(bmp, x, y), Is.True, $"on the edge at {x},{y}");
            Assert.That(Inked(bmp, 150, 150), Is.False, "empty inside");
            Assert.That(Inked(bmp, 150, 280), Is.False, "nothing where the mouse only passed");
            Assert.That(Inked(bmp, toX - 17, toY - 8) || Inked(bmp, toX - 17, toY + 8) || Inked(bmp, toX + 17, toY - 8) || Inked(bmp, toX + 17, toY + 8), Is.False, "no arrowhead");
        });
    }

    [TestCase(220, 100)]
    [TestCase(80, 240)]
    public void A_flat_rectangle_still_shows(int toX, int toY)
    {
        using var bmp = Paint(Box(new PointF(80, 100), new PointF(toX, toY)));
        Assert.That(Inked(bmp, (80 + toX) / 2, (100 + toY) / 2), Is.True);
    }

    [Test]
    public void Shift_changes_the_pen_of_a_rectangle_and_ctrl_changes_nothing()
    {
        var ink = Box(new PointF(80, 100), new PointF(220, 200));
        Assert.That(ink.SetPen(new InkPen(Color.Red, Width, Arrow: true)).IsEmpty, Is.True, "Ctrl");

        var changed = ink.SetPen(new InkPen(Color.Yellow, 30, Arrow: false, Highlighter: true));
        Assert.That(changed.Contains(new RectangleF(65, 85, 170, 130)), Is.True, "repaints the broad edges");
        using var bmp = Paint(ink);
        Assert.That(bmp.GetPixel(150, 110).A, Is.InRange(50, 200), "broad and see-through");
        Assert.That(bmp.GetPixel(150, 150).A, Is.Zero, "still empty inside");
    }

    [Test]
    public void A_stroke_that_has_not_moved_yet_is_a_dot()
    {
        using var bmp = Paint(Stroke(arrow: false, new PointF(150, 150)));
        Assert.That(Inked(bmp, 150, 150), Is.True);
        Assert.That(Inked(bmp, 158, 150), Is.False);
    }

    [Test]
    public void A_line_has_a_faint_shadow_just_below_it()
    {
        using var bmp = Paint(Stroke(arrow: false, new PointF(50, 150), new PointF(250, 150))); // solid from row 148 to 152
        var below = bmp.GetPixel(150, 154);
        Assert.Multiple(() =>
        {
            Assert.That(below.A, Is.InRange(20, 60));
            Assert.That(below.R, Is.LessThan(20), "black, not the ink's colour");
            Assert.That(bmp.GetPixel(150, 145).A, Is.Zero, "none above");
            Assert.That(bmp.GetPixel(150, 148), Is.EqualTo(bmp.GetPixel(150, 150)), "the line itself isn't shifted");
        });
    }

    [TestCase(false, 185, 210)]
    [TestCase(true, 70, 90)]
    public void Halfway_through_its_fade_a_stroke_is_three_quarters_there(bool highlighter, int least, int most)
    {
        var ink = Stroke(arrow: false, new PointF(50, 150), new PointF(250, 150));
        ink.SetPen(new InkPen(Color.Red, Width, Arrow: false, highlighter));
        ink.End(0);
        ink.Tick(3000 + (long)(Tuning.InkFadeMs / 2), fadeSeconds: 3);
        using var bmp = Paint(ink);
        Assert.That(bmp.GetPixel(150, 150).A, Is.InRange(least, most));
    }

    [Test]
    public void Strokes_outside_the_area_being_redrawn_are_skipped()
    {
        using var bmp = Paint(Stroke(arrow: false, new PointF(50, 50), new PointF(100, 50)), clip: new RectangleF(200, 200, 50, 50));
        Assert.That(bmp.GetPixel(75, 50).A, Is.Zero);
    }
}
