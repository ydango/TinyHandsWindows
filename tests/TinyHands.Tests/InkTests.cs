namespace TinyHands.Tests;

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
        var ink = Stroke(1000, (10, 10), (50, 50), (90, 20));
        Assert.That(ink.IsFading(fadeSeconds: 3), Is.True);

        Assert.That(ink.Tick(1000 + 2999, fadeSeconds: 3).IsEmpty, Is.True, "still waiting");
        Assert.That(ink.Count, Is.EqualTo(1));

        Assert.That(ink.Tick(1000 + 3300, fadeSeconds: 3).IsEmpty, Is.False, "fading: needs a repaint");
        Assert.That(ink.Count, Is.EqualTo(1));

        Assert.That(ink.Tick(1000 + 3600, fadeSeconds: 3).IsEmpty, Is.False, "gone: its area is repainted one last time");
        Assert.That(ink.Count, Is.Zero);
        Assert.That(ink.Tick(1000 + 9999, fadeSeconds: 3).IsEmpty, Is.True);
    }

    [Test]
    public void Fade_off_keeps_strokes_until_cleared()
    {
        var ink = Stroke(0, (10, 10), (50, 50));
        Assert.That(ink.IsFading(fadeSeconds: 0), Is.False);
        Assert.That(ink.Tick(long.MaxValue / 2, fadeSeconds: 0).IsEmpty, Is.True);
        Assert.That(ink.Count, Is.EqualTo(1));
    }

    [Test]
    public void A_very_short_fade_time_still_leaves_half_a_second()
    {
        var ink = Stroke(1000, (10, 10), (50, 50));
        Assert.That(ink.Tick(1000 + 499, fadeSeconds: 0.1).IsEmpty, Is.True);
        Assert.That(ink.Tick(1000 + 510, fadeSeconds: 0.1).IsEmpty, Is.False);
    }

    [Test]
    public void A_stroke_still_being_drawn_never_fades()
    {
        var ink = new Ink();
        ink.Begin(new PointF(0, 0), 4);
        ink.Extend(new PointF(40, 40), false);
        Assert.That(ink.IsDrawing, Is.True);
        Assert.That(ink.Tick(1_000_000, fadeSeconds: 1).IsEmpty, Is.True);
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
        var arrowPen = new InkPen(ink.Color, 4, Arrow: true);
        var withArrow = ink.SetPen(arrowPen);
        Assert.That(withArrow.IsEmpty, Is.False);
        Assert.That(withArrow.Height, Is.GreaterThan(plain.Height));
        Assert.That(ink.SetPen(arrowPen).IsEmpty, Is.True, "no change, nothing to repaint");
    }

    [Test]
    public void Extending_without_a_stroke_does_nothing()
    {
        var ink = new Ink();
        Assert.That(ink.Extend(new PointF(1, 1), false).IsEmpty, Is.True);
        Assert.That(ink.SetPen(new InkPen(Color.Red, 4, Arrow: true)).IsEmpty, Is.True);
        ink.End(0);
        Assert.That(ink.Count, Is.Zero);
    }

    [Test]
    public void Clear_removes_everything_and_reports_where()
    {
        var ink = Stroke(0, (10, 10), (50, 50));
        ink.Begin(new PointF(500, 400), 4);
        ink.Extend(new PointF(600, 450), false);
        var area = ink.Clear();
        Assert.That(ink.Count, Is.Zero);
        Assert.That(ink.IsDrawing, Is.False);
        Assert.That(area.Contains(10, 10), Is.True);
        Assert.That(area.Contains(600, 450), Is.True);
        ink.Extend(new PointF(700, 500), false); // the button is still down
        Assert.That(ink.Count, Is.Zero, "moving on doesn't bring the line back");
    }

    [Test]
    public void Undo_takes_away_the_newest_stroke_and_reports_where()
    {
        var ink = Stroke(0, (10, 10), (50, 50));
        ink.Begin(new PointF(500, 400), 4);
        ink.Extend(new PointF(600, 450), false);
        ink.End(0);
        var area = ink.RemoveNewest();
        Assert.That(ink.Count, Is.EqualTo(1));
        Assert.That(area.Contains(600, 450), Is.True);
        Assert.That(area.Contains(10, 10), Is.False, "the older one stays");
        ink.RemoveNewest();
        Assert.That(ink.Count, Is.Zero);
        Assert.That(ink.RemoveNewest().IsEmpty, Is.True, "nothing left");
    }

    [Test]
    public void Undo_takes_away_a_stroke_still_being_drawn()
    {
        var ink = new Ink();
        ink.Begin(new PointF(0, 0), 4);
        ink.Extend(new PointF(40, 40), false);
        ink.RemoveNewest();
        Assert.That(ink.IsDrawing, Is.False);
        ink.Extend(new PointF(80, 80), false); // the button is still down
        Assert.That(ink.Count, Is.Zero, "moving on doesn't bring the line back");
    }

    [Test]
    public void Cleared_strokes_come_back_whole_and_wait_again_before_they_fade()
    {
        var ink = Stroke(1000, (10, 10), (50, 50));
        ink.Begin(new PointF(500, 400), 4); // still being drawn when it is cleared
        ink.Extend(new PointF(600, 450), false);
        ink.Tick(1000 + 3300, fadeSeconds: 3); // the first is half gone
        var before = ink.Copy();
        var cleared = ink.Clear();

        Assert.That(ink.BringBack(before, now: 50_000), Is.EqualTo(cleared), "the same area");
        Assert.That(ink.Count, Is.EqualTo(2));
        Assert.That(ink.IsDrawing, Is.False);
        Assert.That(ink.Tick(50_000 + 2999, fadeSeconds: 3).IsEmpty, Is.True, "still waiting");
        ink.Tick(50_000 + 3600, fadeSeconds: 3);
        Assert.That(ink.Count, Is.Zero, "both fade, also the one that was never finished");
    }

    [Test]
    public void A_stroke_that_comes_back_is_as_dark_as_before()
    {
        var ink = Stroke(1000, (20, 50), (180, 50));
        string Look()
        {
            using var bmp = new Bitmap(200, 100, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bmp)) ink.Draw(g, new RectangleF(0, 0, 200, 100));
            return bmp.GetPixel(100, 50).ToString();
        }
        string whole = Look();
        ink.Tick(1000 + 3300, fadeSeconds: 3);
        Assert.That(Look(), Is.Not.EqualTo(whole), "half gone");
        var before = ink.Copy();
        ink.Clear();
        ink.BringBack(before, now: 50_000);
        Assert.That(Look(), Is.EqualTo(whole));
    }

    [Test]
    public void The_monitor_with_the_newest_stroke_can_be_told()
    {
        var first = Stroke(0, (10, 10), (50, 50));
        var second = Stroke(0, (10, 10), (50, 50));
        Assert.That(second.Newest, Is.GreaterThan(first.Newest));
        Assert.That(new Ink().Newest, Is.Zero);
        var before = first.Copy();
        first.Clear();
        first.BringBack(before, now: 0);
        Assert.That(second.Newest, Is.GreaterThan(first.Newest), "coming back doesn't make a stroke newer");
    }

    [Test]
    public void Drawing_paints_pixels_inside_the_reported_area_only()
    {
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

    private static Bitmap DrawOnWhite(Action<Ink> draw)
    {
        var ink = new Ink { Color = Tuning.HighlighterColor };
        draw(ink);
        var page = new Bitmap(300, 200);
        using var g = Graphics.FromImage(page);
        g.Clear(Color.White);
        g.FillRectangle(Brushes.Black, 140, 0, 20, 200); // "text" to read through the ink
        ink.Draw(g, new RectangleF(0, 0, 300, 200));
        return page;
    }

    [Test]
    public void The_highlighter_is_broad_yellow_and_see_through()
    {
        using var page = DrawOnWhite(ink =>
        {
            ink.Begin(new PointF(20, 100), 30, highlighter: true);
            ink.Extend(new PointF(280, 100), arrow: false);
        });
        var onPaper = page.GetPixel(80, 100);
        var onText = page.GetPixel(150, 100);
        Assert.Multiple(() =>
        {
            Assert.That(onPaper.R > 240 && onPaper.G > 230 && onPaper.B < 170, Is.True, $"yellow on white, was {onPaper}");
            Assert.That(onText.GetBrightness(), Is.LessThan(0.25f), "black text stays dark");
            Assert.That(page.GetPixel(80, 112), Is.EqualTo(onPaper), "broad");
            Assert.That(page.GetPixel(80, 120).ToArgb(), Is.EqualTo(Color.White.ToArgb()), "no shadow");
        });
    }

    [Test]
    public void A_highlighter_stroke_that_crosses_itself_is_not_darker_there()
    {
        using var page = DrawOnWhite(ink =>
        {
            ink.Begin(new PointF(20, 100), 20, highlighter: true);
            foreach (var p in new[] { new PointF(120, 100), new PointF(120, 40), new PointF(70, 40), new PointF(70, 180) }) ink.Extend(p, false);
        });
        Assert.That(page.GetPixel(70, 100), Is.EqualTo(page.GetPixel(40, 100)));
    }

    [Test]
    public void The_highlighter_never_gets_an_arrowhead()
    {
        var ink = new Ink();
        ink.Begin(new PointF(100, 100), 20, highlighter: true);
        var plain = ink.Extend(new PointF(200, 100), arrow: false);
        Assert.That(ink.Extend(new PointF(200, 100), arrow: true), Is.EqualTo(plain));
        Assert.That(ink.SetPen(new InkPen(ink.Color, 20, Arrow: true, Highlighter: true)).IsEmpty, Is.True);
    }

    [Test]
    public void Switching_pens_mid_stroke_restyles_the_whole_stroke_and_back()
    {
        var line = new InkPen(Color.Blue, 6, Arrow: false);
        var marker = new InkPen(Tuning.HighlighterColor, 30, Arrow: false, Highlighter: true);
        Bitmap Page(params InkPen[] pens) => DrawOnWhite(ink =>
        {
            ink.Color = line.Color;
            ink.Begin(new PointF(20, 100), line.Width);
            ink.Extend(new PointF(280, 100), arrow: false);
            foreach (var pen in pens) Assert.That(ink.SetPen(pen).Contains(new RectangleF(20, 85, 260, 30)), Is.True, "repaints the broad stroke, coming and going");
        });
        using var switched = Page(marker);
        using var back = Page(marker, line);
        Assert.Multiple(() =>
        {
            Assert.That(switched.GetPixel(30, 112).B, Is.LessThan(170), "yellow from the very start of the stroke");
            Assert.That(back.GetPixel(30, 112).ToArgb(), Is.EqualTo(Color.White.ToArgb()), "narrow again");
            Assert.That(back.GetPixel(80, 100).ToArgb(), Is.EqualTo(Color.Blue.ToArgb()));
        });
    }

    [Test]
    public void Switching_pens_leaves_finished_strokes_alone()
    {
        var ink = Stroke(0, (10, 10), (50, 50));
        Assert.That(ink.SetPen(new InkPen(Tuning.HighlighterColor, 30, Arrow: false, Highlighter: true)).IsEmpty, Is.True);
    }

    [Test]
    public void Tiny_movements_are_ignored_until_they_add_up()
    {
        var ink = new Ink();
        ink.Begin(new PointF(100, 100), 4);
        float right = ink.Extend(new PointF(101, 100), false).Right;
        Assert.That(ink.Extend(new PointF(101, 100), false).Right, Is.EqualTo(right));
        Assert.That(ink.Extend(new PointF(101, 101), false).Right, Is.EqualTo(right + 1), "1 across and 1 down is far enough");
        Assert.That(ink.Extend(new PointF(110, 101), false).Right, Is.EqualTo(right + 10));
    }

    [Test]
    public void Older_strokes_go_on_fading_while_a_new_one_is_drawn()
    {
        var ink = Stroke(1000, (10, 10), (50, 50));
        ink.Begin(new PointF(100, 100), 4);
        Assert.That(ink.IsFading(fadeSeconds: 3), Is.True);
        Assert.That(ink.Tick(1000 + 3300, fadeSeconds: 3).IsEmpty, Is.False);
    }

    [Test]
    public void A_pen_that_differs_only_in_colour_or_width_still_repaints()
    {
        var ink = new Ink { Color = Color.Blue };
        ink.Begin(new PointF(100, 100), 4);
        Assert.That(ink.SetPen(new InkPen(Color.Blue, 4, Arrow: false)).IsEmpty, Is.True, "the same pen");
        Assert.That(ink.SetPen(new InkPen(Color.Red, 4, Arrow: false)).IsEmpty, Is.False, "colour");
        Assert.That(ink.SetPen(new InkPen(Color.Red, 8, Arrow: false)).IsEmpty, Is.False, "width");
    }
}
