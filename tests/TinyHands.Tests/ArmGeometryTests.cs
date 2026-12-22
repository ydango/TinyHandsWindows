namespace TinyHands.Tests;

public class ArmGeometryTests
{
    // Landmarks like a typical hand picture: fingertip 2% from the top, wrist at 30%, handle at 85%.
    private static readonly HandShape Shape = new(
        Aspect: 0.25, HandTop: 0.016, Tip: 0.02, Wrist: 0.30, StickEnd: 0.85,
        TipX: 0.42, StickX: 0.5, HandMinX: 0.1, HandMaxX: 0.9, StickMinX: 0.46, StickMaxX: 0.54);

    /// The size base when a w×h monitor is the main one.
    private static float Base(int w, int h) => ArmGeometry.SizeBase(new Size(w, h), 96, 96);

    /// Where the fingertip ends up on screen for a pose, computed from the pose alone.
    private static PointF Fingertip(HandShape a, Pose p)
    {
        double scale = p.HandHeight / (a.Wrist - a.HandTop);
        double lx = (a.TipX - a.StickX) * p.PictureWidth;
        double ly = -(p.StickLength + (a.Wrist - a.Tip) * scale);
        double d = p.Degrees * Math.PI / 180; // GDI+: clockwise on a y-down screen
        return new PointF(
            (float)(p.GripX + lx * Math.Cos(d) - ly * Math.Sin(d)),
            (float)(p.GripY + lx * Math.Sin(d) + ly * Math.Cos(d)));
    }

    private static readonly object[] Screens =
    {
        new object[] { 1920, 1080, 0.5f, 0.5f },
        new object[] { 1920, 1080, 0.05f, 0.05f },  // top-left corner
        new object[] { 1920, 1080, 0.95f, 0.1f },   // top-right
        new object[] { 1920, 1080, 0.3f, 0.75f },
        new object[] { 3840, 2160, 0.5f, 0.3f },
        new object[] { 1440, 2560, 0.5f, 0.2f },    // portrait
        new object[] { 3440, 1440, 0.1f, 0.5f },    // ultrawide
    };

    [TestCaseSource(nameof(Screens))]
    public void The_fingertip_lands_on_the_cursor(int w, int h, float fx, float fy)
    {
        var cursor = new PointF(w * fx, h * fy);
        float grip = (float)ArmGeometry.GripTargetX(cursor.X, w);
        var pose = ArmGeometry.Hand(Shape, cursor, grip, h, Base(w, h), pointerSize: 0.13, press: 0, shadow: true);
        var tip = Fingertip(Shape, pose);
        Assert.Multiple(() =>
        {
            Assert.That(tip.X, Is.EqualTo(cursor.X).Within(0.5f));
            Assert.That(tip.Y, Is.EqualTo(cursor.Y).Within(0.5f));
        });
    }

    [TestCase(0.0)]
    [TestCase(0.5)]
    [TestCase(1.0)]
    public void Pressing_keeps_the_fingertip_on_the_cursor(double press)
    {
        var cursor = new PointF(700, 400);
        var pose = ArmGeometry.Hand(Shape, cursor, 1200, 1080, Base(1920, 1080), 0.13, press, shadow: true);
        var tip = Fingertip(Shape, pose);
        Assert.That(Math.Abs(tip.X - cursor.X) + Math.Abs(tip.Y - cursor.Y), Is.LessThanOrEqualTo(1));
    }

    [Test]
    public void Pressing_shrinks_the_hand_and_lowers_the_shadow()
    {
        var up = ArmGeometry.Hand(Shape, new PointF(700, 400), 1200, 1080, Base(1920, 1080), 0.13, 0, true);
        var down = ArmGeometry.Hand(Shape, new PointF(700, 400), 1200, 1080, Base(1920, 1080), 0.13, 1, true);
        Assert.That(down.HandHeight, Is.LessThan(up.HandHeight));
        Assert.That(down.ShadowY, Is.LessThan(up.ShadowY));
        Assert.That(down.Key, Is.Not.EqualTo(up.Key));
    }

    [Test]
    public void The_stick_is_held_below_the_bottom_edge()
    {
        var pose = ArmGeometry.Hand(Shape, new PointF(960, 540), 1500, 1080, Base(1920, 1080), 0.13, 0, true);
        Assert.That(pose.GripY, Is.GreaterThan(1080));
    }

    [Test]
    public void Hand_size_follows_the_shorter_side_so_portrait_and_landscape_match()
    {
        var landscape = ArmGeometry.Hand(Shape, new PointF(500, 500), 900, 2160, Base(3840, 2160), 0.13, 0, true);
        var portrait = ArmGeometry.Hand(Shape, new PointF(500, 500), 900, 3840, Base(2160, 3840), 0.13, 0, true);
        Assert.That(portrait.HandHeight, Is.EqualTo(landscape.HandHeight));
        Assert.That(landscape.HandHeight, Is.EqualTo(0.13f * 2160).Within(0.01f));
    }

    [Test]
    public void A_cursor_right_next_to_the_grip_still_gets_a_short_stick()
    {
        // Cursor at the very bottom, directly over the grip: the stick can't get shorter than its minimum.
        var pose = ArmGeometry.Hand(Shape, new PointF(1000, 1079), 1000, 1080, Base(1920, 1080), 0.13, 0, true);
        Assert.That(pose.StickLength, Is.GreaterThanOrEqualTo(0.05f * 1080 - 0.01f));
        Assert.That(float.IsFinite(pose.Degrees), Is.True);
    }

    [Test]
    public void No_shadow_means_no_offset()
    {
        var pose = ArmGeometry.Hand(Shape, new PointF(700, 400), 1200, 1080, Base(1920, 1080), 0.13, 0, shadow: false);
        Assert.That(pose.ShadowX, Is.Zero);
        Assert.That(pose.ShadowY, Is.Zero);
    }

    [TestCaseSource(nameof(Screens))]
    public void The_redraw_box_contains_the_cursor_and_the_grip(int w, int h, float fx, float fy)
    {
        var cursor = new PointF(w * fx, h * fy);
        float grip = (float)ArmGeometry.GripTargetX(cursor.X, w);
        var pose = ArmGeometry.Hand(Shape, cursor, grip, h, Base(w, h), 0.13, 0, true);
        Assert.That(pose.Box.Contains(cursor), Is.True, "cursor");
        Assert.That(pose.Box.Contains(new PointF(pose.GripX, pose.GripY - 1)), Is.True, "grip");
    }

    [Test]
    public void Same_input_gives_the_same_key_so_unchanged_frames_are_skipped()
    {
        var a = ArmGeometry.Hand(Shape, new PointF(700, 400), 1200, 1080, Base(1920, 1080), 0.13, 0, true);
        var b = ArmGeometry.Hand(Shape, new PointF(700, 400), 1200, 1080, Base(1920, 1080), 0.13, 0, true);
        var c = ArmGeometry.Hand(Shape, new PointF(720, 400), 1200, 1080, Base(1920, 1080), 0.13, 0, true);
        Assert.That(b.Key, Is.EqualTo(a.Key));
        Assert.That(c.Key, Is.Not.EqualTo(a.Key));
    }

    [TestCase(0, 1920, 576)]        // never further left than 15% of the width
    [TestCase(960, 1920, 1536)]     // 30% of the width to the right of the cursor
    [TestCase(1900, 1920, 2016)]    // up to 5% past the right edge
    public void Grip_follows_the_cursor_within_limits(double cursorX, double width, double expected)
    {
        Assert.That(ArmGeometry.GripTargetX(cursorX, width), Is.EqualTo(expected).Within(0.001));
    }

    [Test]
    public void Laser_dot_is_centred_on_the_cursor_and_grows_when_pressed()
    {
        var c = new PointF(300, 200);
        var up = ArmGeometry.Laser(c, Base(1920, 1080), 0.13, 0);
        var down = ArmGeometry.Laser(c, Base(1920, 1080), 0.13, 1);
        Assert.That(up.Laser, Is.True);
        Assert.That(up.Cursor, Is.EqualTo(c));
        Assert.That(down.Radius, Is.GreaterThan(up.Radius));
        Assert.That(up.Box.X + up.Box.Width / 2, Is.EqualTo(c.X).Within(0.01f));
        Assert.That(up.Box.Y + up.Box.Height / 2, Is.EqualTo(c.Y).Within(0.01f));
    }

    [TestCase(800, 600)]
    [TestCase(1920, 1080)]
    [TestCase(3840, 2160)]
    public void Laser_dot_is_never_tiny(int w, int h)
    {
        Assert.That(ArmGeometry.Laser(new PointF(10, 10), Base(w, h), 0.06, 0).Radius, Is.GreaterThanOrEqualTo(6));
    }

    [TestCase(96, 96, 2160f)]
    [TestCase(96, 144, 3240f)]  // a screen at 150% next to a main one at 100%
    [TestCase(192, 96, 1080f)]  // a screen at 100% next to a main one at 200%
    public void Sizes_come_from_the_main_monitor_adjusted_for_display_scaling(int mainDpi, int dpi, float expected) =>
        Assert.That(ArmGeometry.SizeBase(new Size(3840, 2160), (uint)mainDpi, (uint)dpi), Is.EqualTo(expected));

    [Test]
    public void The_hand_is_the_same_size_on_every_monitor()
    {
        float sizeBase = Base(3840, 2160); // the main monitor
        var heights = new[] { 2160, 1440, 2560, 3840 }.Select(monitorHeight =>
            ArmGeometry.Hand(Shape, new PointF(700, 400), 1200, monitorHeight, sizeBase, 0.13, 0, true).HandHeight);
        Assert.That(heights.Distinct().Count(), Is.EqualTo(1));
    }

    [Test]
    public void Ink_gets_thicker_on_bigger_monitors_but_never_below_3px()
    {
        Assert.That(ArmGeometry.InkWidth(Base(320, 240)), Is.EqualTo(3));
        Assert.That(ArmGeometry.InkWidth(Base(3840, 2160)), Is.GreaterThan(ArmGeometry.InkWidth(Base(1920, 1080))));
        Assert.That(ArmGeometry.InkWidth(Base(1440, 2560)), Is.EqualTo(ArmGeometry.InkWidth(Base(2560, 1440))));
    }

    // A stick thicker than the bamboo cane, and a fingertip well to the side of it.
    private static readonly HandShape Lopsided = Shape with { TipX = 0.12, StickMinX = 0.2, StickMaxX = 0.8 };

    private static IEnumerable<object[]> Poses() =>
        from lopsided in new[] { false, true }
        from shadow in new[] { true, false }
        from cursor in new[] { new PointF(100, 100), new PointF(960, 540), new PointF(1880, 60), new PointF(1900, 1000), new PointF(20, 1060) }
        from size in new[] { 0.09, 0.24 }
        select new object[] { lopsided, cursor.X, cursor.Y, size, shadow };

    /// Too small a box leaves trails on the screen; too big a one makes every frame slow.
    [TestCaseSource(nameof(Poses))]
    public void The_redraw_box_fits_the_hand_the_stick_and_the_shadow_closely(bool lopsided, float x, float y, double size, bool shadow)
    {
        var shape = lopsided ? Lopsided : Shape;
        var cursor = new PointF(x, y);
        float grip = (float)ArmGeometry.GripTargetX(cursor.X, 1920);
        var p = ArmGeometry.Hand(shape, cursor, grip, 1080, Base(1920, 1080), size, 0, shadow);

        // The corners of what is drawn, in the arm's own frame: grip at the origin, stick pointing up.
        double Side(double column) => (column - shape.StickX) * p.PictureWidth;
        double cane = Tuning.BambooWidth / 2 * p.HandHeight;
        double left = Math.Min(Side(shape.StickMinX), -cane), right = Math.Max(Side(shape.StickMaxX), cane);
        double wrist = -p.StickLength, top = wrist - p.HandHeight;
        var corners = new[]
        {
            (Side(shape.HandMinX), top), (Side(shape.HandMaxX), top), (Side(shape.HandMinX), wrist), (Side(shape.HandMaxX), wrist),
            (left, wrist), (right, wrist), (left, 0), (right, 0),
        };
        double turn = p.Degrees * Math.PI / 180;
        var onScreen = corners.SelectMany(c =>
        {
            double atX = p.GripX + c.Item1 * Math.Cos(turn) - c.Item2 * Math.Sin(turn);
            double atY = p.GripY + c.Item1 * Math.Sin(turn) + c.Item2 * Math.Cos(turn);
            return new[] { (X: atX, Y: atY), (X: atX + p.ShadowX, Y: atY + p.ShadowY) };
        }).ToArray();

        double margin = Math.Max(8, p.HandHeight / 25); // for soft edges and the shadow's blur
        var spare = Is.InRange(margin - 0.1, margin * 1.5);
        Assert.Multiple(() =>
        {
            Assert.That(onScreen.Min(c => c.X) - p.Box.Left, spare, "left");
            Assert.That(onScreen.Min(c => c.Y) - p.Box.Top, spare, "top");
            Assert.That(p.Box.Right - onScreen.Max(c => c.X), spare, "right");
            Assert.That(p.Box.Bottom - onScreen.Max(c => c.Y), spare, "bottom");
        });
    }

    [Test]
    public void A_fingertip_far_to_the_side_still_lands_on_the_cursor()
    {
        var cursor = new PointF(700, 900); // close to the grip, where being off to the side matters most
        var tip = Fingertip(Lopsided, ArmGeometry.Hand(Lopsided, cursor, 1000, 1080, Base(1920, 1080), 0.24, 0, true));
        Assert.That(tip.X, Is.EqualTo(cursor.X).Within(0.1f));
        Assert.That(tip.Y, Is.EqualTo(cursor.Y).Within(0.1f));
    }

    [Test]
    public void The_grip_and_the_shadow_scale_with_the_screen()
    {
        var pose = ArmGeometry.Hand(Shape, new PointF(700, 400), 1200, 1080, 1000, 0.13, 0, true);
        Assert.Multiple(() =>
        {
            Assert.That(pose.GripY - 1080, Is.EqualTo(1000 * Tuning.GripBelowEdge).Within(0.01));
            Assert.That(pose.ShadowY, Is.EqualTo(1000 * Tuning.ShadowLift).Within(0.01));
            Assert.That(pose.ShadowX, Is.EqualTo(1000 * Tuning.ShadowLift * Tuning.ShadowSideways).Within(0.01));
        });
    }

    [Test]
    public void The_laser_dot_follows_the_pointer_size_and_its_glow_fits_the_redraw_box()
    {
        var c = new PointF(300, 200);
        var normal = ArmGeometry.Laser(c, 2160, Tuning.DefaultPointerSize, 0);
        var big = ArmGeometry.Laser(c, 2160, Tuning.DefaultPointerSize * 2, 0);
        Assert.That(normal.Radius, Is.EqualTo(2160 * Tuning.LaserRadius).Within(0.01));
        Assert.That(big.Radius, Is.EqualTo(normal.Radius * 2).Within(0.01));
        Assert.That(normal.Box.Width / 2, Is.InRange(normal.Radius * Tuning.LaserGlow + 1, normal.Radius * Tuning.LaserGlow + 4));
        Assert.That(ArmGeometry.Laser(new PointF(301, 200), 2160, Tuning.DefaultPointerSize, 0).Key, Is.Not.EqualTo(normal.Key), "a move is redrawn");
    }

    [Test]
    public void The_highlighter_is_broad_on_every_screen()
    {
        Assert.That(ArmGeometry.HighlighterWidth(600), Is.EqualTo(Tuning.HighlighterMinWidth));
        Assert.That(ArmGeometry.HighlighterWidth(2160), Is.EqualTo(2160 * Tuning.HighlighterWidth));
    }
}
