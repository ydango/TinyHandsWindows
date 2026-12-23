namespace TinyHands.Tests;

/// Renders real frames offscreen (no windows, no hooks) and checks the pixels.
public class RenderTests
{
    private static PointerStyle Style(string id) => PointerStyles.Find(id)!;

    /// Distance from `p` to the nearest pixel at least this opaque.
    private static double NearestOpaque(Bitmap bmp, PointF p, int alpha = 128)
    {
        double best = double.MaxValue;
        int r = 60;
        for (int y = Math.Max(0, (int)p.Y - r); y < Math.Min(bmp.Height, (int)p.Y + r); y++)
            for (int x = Math.Max(0, (int)p.X - r); x < Math.Min(bmp.Width, (int)p.X + r); x++)
                if (bmp.GetPixel(x, y).A >= alpha)
                    best = Math.Min(best, Math.Sqrt((x - p.X) * (x - p.X) + (y - p.Y) * (y - p.Y)));
        return best;
    }

    /// How many solid pixels lie in the strip just past the cursor, away from the grip.
    /// The fingertip must end at the cursor, not cover it and carry on.
    private static int OpaqueBeyondTip(Bitmap bmp, PointF cursor, PointF grip)
    {
        double dx = cursor.X - grip.X, dy = cursor.Y - grip.Y, len = Math.Sqrt(dx * dx + dy * dy);
        dx /= len; dy /= len;
        int count = 0;
        for (int d = 6; d <= 40; d++)
        {
            int x = (int)Math.Round(cursor.X + dx * d), y = (int)Math.Round(cursor.Y + dy * d);
            if (x >= 0 && y >= 0 && x < bmp.Width && y < bmp.Height && bmp.GetPixel(x, y).A >= 128) count++;
        }
        return count;
    }

    [TestCase(0.5f, 0.45f)]
    [TestCase(0.15f, 0.2f)]
    [TestCase(0.85f, 0.7f)]
    public void Classic_hand_fingertip_touches_the_cursor(float fx, float fy)
    {
        TestSetup.Reset().ShowShadow = false;
        const int w = 1280, h = 720;
        var cursor = new PointF(w * fx, h * fy);
        using var frame = Overlay.RenderFrame(Style(PointerStyles.ClassicId), w, h, cursor);
        Assert.That(NearestOpaque(frame, cursor), Is.LessThanOrEqualTo(4));
        var grip = new PointF((float)ArmGeometry.GripTargetX(cursor.X, w), h + 0.12f * h);
        Assert.That(OpaqueBeyondTip(frame, cursor, grip), Is.Zero);
    }

    [Test]
    public void Every_hand_touches_the_cursor_and_its_stick_reaches_the_edge_of_the_screen()
    {
        TestSetup.Reset().ShowShadow = false;
        const int w = 960, h = 540;
        Assert.Multiple(() =>
        {
            foreach (var style in PointerStyles.All.Where(s => s.Kind == StyleKind.Hand))
            {
                foreach (var cursor in new PointF[] { new(144, 108), new(480, 243), new(816, 378) })
                {
                    using var frame = Overlay.RenderFrame(style, w, h, cursor);
                    Assert.That(NearestOpaque(frame, cursor), Is.LessThanOrEqualTo(1), $"{style.Id} at {cursor}: the fingertip");
                    var grip = new PointF((float)ArmGeometry.GripTargetX(cursor.X, w), h * 1.12f);
                    Assert.That(OpaqueBeyondTip(frame, cursor, grip), Is.Zero, $"{style.Id} at {cursor}: past the fingertip");
                    bool atEdge = Enumerable.Range(0, w).Any(x => frame.GetPixel(x, h - 1).A > 128)
                        || Enumerable.Range(0, h).Any(y => frame.GetPixel(w - 1, y).A > 128);
                    Assert.That(atEdge, Is.True, $"{style.Id} at {cursor}: the stick");
                }
            }
        });
    }

    [TestCase(PointerStyles.ClassicId, true, false)]
    [TestCase(PointerStyles.ClassicId, false, true, TestName = "On a bamboo cane")]
    [TestCase(PointerStyles.LaserId, false, false)]
    public void Redrawing_only_what_changed_gives_the_same_picture_as_redrawing_everything(string id, bool shadow, bool bamboo)
    {
        var settings = TestSetup.Reset();
        (settings.ShowShadow, settings.BambooHandle) = (shadow, bamboo);
        var places = Enumerable.Range(0, 12).Select(i => new PointF(100 + i * 170 % 430, 90 + i * 110 % 290)).ToList(); // all over the place
        using var changed = Overlay.RenderMoves(Style(id), 640, 480, places, whole: false);
        using var everything = Overlay.RenderMoves(Style(id), 640, 480, places, whole: true);
        int different = 0, most = 0;
        for (int y = 0; y < 480; y++)
        {
            for (int x = 0; x < 640; x++)
            {
                var (a, b) = (changed.GetPixel(x, y), everything.GetPixel(x, y));
                if (a == b) continue;
                different++;
                most = Math.Max(most, Math.Max(Math.Abs(a.A - b.A), Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)))));
            }
        }
        Assert.That(different, Is.Zero, $"pixels that differ, by up to {most}");
    }

    [Test]
    public void Everything_drawn_is_inside_the_pose_box_so_redraws_leave_no_trails()
    {
        TestSetup.Reset().ShowShadow = true;
        const int w = 1280, h = 720;
        var cursor = new PointF(500, 300);
        using var frame = Overlay.RenderFrame(Style(PointerStyles.ClassicId), w, h, cursor);
        using var asset = HandAsset.Load(Style(PointerStyles.ClassicId))!;
        var pose = ArmGeometry.Hand(asset.Shape, cursor, (float)ArmGeometry.GripTargetX(cursor.X, w), h, Math.Min(w, h), 0.13, 0, shadow: true);
        var box = Rectangle.Inflate(Rectangle.Round(pose.Box), 1, 1);
        int drawn = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (frame.GetPixel(x, y).A > 0)
                {
                    drawn++;
                    Assert.That(box.Contains(x, y), Is.True, $"pixel ({x},{y}) is outside the redraw box {box}");
                }
        Assert.That(drawn, Is.GreaterThan(1000));
    }

    [Test]
    public void Laser_dot_is_red_and_centred_on_the_cursor()
    {
        TestSetup.Reset();
        var cursor = new PointF(400, 300);
        using var frame = Overlay.RenderFrame(Style(PointerStyles.LaserId), 800, 600, cursor);
        Assert.That(frame.GetPixel(400, 300).A, Is.EqualTo(255), "hot spot in the middle");
        var pose = ArmGeometry.Laser(cursor, 600, Settings.Current.PointerSize, 0);
        int ring = (int)Math.Round(pose.Radius * 0.8);
        foreach (var (dx, dy) in new[] { (ring, 0), (-ring, 0), (0, ring), (0, -ring) })
        {
            var c = frame.GetPixel(400 + dx, 300 + dy);
            Assert.That(c.A > 200 && c.R > 200 && c.G < 140 && c.B < 140, Is.True, $"ring pixel at ({dx},{dy}) is {c}");
        }
        Assert.That(frame.GetPixel(10, 10).A, Is.Zero);
        Assert.That(frame.GetPixel(400, 10).A, Is.Zero);
    }

    [Test]
    public void Ink_is_drawn_with_the_pointer()
    {
        TestSetup.Reset();
        using var frame = Overlay.RenderFrame(Style(PointerStyles.LaserId), 800, 600, new PointF(700, 500), ink: ink =>
        {
            ink.Color = Color.Blue;
            ink.Begin(new PointF(100, 100), 6);
            ink.Extend(new PointF(300, 100), arrow: false);
        });
        var c = frame.GetPixel(200, 100);
        Assert.That(c.A > 200 && c.B > 150 && c.R < 80, Is.True, $"ink pixel is {c}");
    }

    [Test]
    public void A_hand_that_cannot_load_falls_back_to_the_laser()
    {
        TestSetup.Reset();
        var missing = new PointerStyle("custom-gone", "Gone", Color.Red, StyleKind.Custom, @"Z:\nowhere\gone.png");
        Assert.That(Overlay.EffectiveStyle(missing), Is.EqualTo(PointerStyles.LaserId));
    }

    [Test]
    public void Built_in_styles_always_include_classic_and_laser_and_ids_are_case_insensitive()
    {
        Assert.That(PointerStyles.Find("classic"), Is.Not.Null);
        Assert.That(PointerStyles.Find("LASER"), Is.Not.Null);
        Assert.That(PointerStyles.Find("no-such-hand"), Is.Null);
        Assert.That(PointerStyles.All.Select(s => s.Id.ToLowerInvariant()), Is.Unique);
    }
}
