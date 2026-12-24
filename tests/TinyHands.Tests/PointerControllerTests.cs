namespace TinyHands.Tests;

public class PointerControllerTests
{
    private const double Frame = 1 / 120.0;
    private static readonly InkPen Pen = new(Color.Purple, 4, Arrow: false);

    private PointerController _p = null!;
    private Ink _ink = null!;
    private bool _tapped;

    [SetUp]
    public void Fresh()
    {
        _p = new PointerController();
        _ink = new Ink();
    }

    private RectangleF Send(InputKind kind, int x, int y, MouseButtons button = MouseButtons.Left, InkPen? pen = null) =>
        _p.Handle(new InputEvent(kind, x, y, button), _ink, pen ?? Pen, now: 1000, out _tapped);

    /// Runs frames until the pointer stops moving; returns how many it took.
    private int SettleFully(double cursorX = 500, double width = 1920)
    {
        for (int i = 1; i <= 10_000; i++)
            if (!_p.Settle(cursorX, width, Frame)) return i;
        Assert.Fail("never settled");
        return -1;
    }

    [Test]
    public void A_tap_presses_in_plays_a_sound_and_springs_back_after_release()
    {
        Send(InputKind.Down, 100, 100);
        Assert.That(_tapped, Is.True);
        Assert.That(_p.Press, Is.EqualTo(1));
        Assert.That(_p.Held, Is.True);

        Send(InputKind.Up, 100, 100);
        Assert.That(_p.Held, Is.False);
        SettleFully();
        Assert.That(_p.Press, Is.Zero);
        Assert.That(_ink.Count, Is.Zero, "a tap draws nothing");
    }

    [Test]
    public void The_press_stays_in_while_the_button_is_held()
    {
        Send(InputKind.Down, 100, 100);
        for (int i = 0; i < 500; i++) _p.Settle(500, 1920, Frame);
        Assert.That(_p.Press, Is.EqualTo(1));
    }

    [Test]
    public void Dragging_past_the_slop_draws_a_stroke_from_where_the_press_started()
    {
        Send(InputKind.Down, 100, 100);
        var changed = Send(InputKind.Drag, 140, 120);
        Assert.That(_ink.IsDrawing, Is.True);
        Assert.That(changed.Contains(100, 100), Is.True, "the stroke starts at the press, not at the first move");
        Assert.That(changed.Contains(140, 120), Is.True);

        Send(InputKind.Up, 150, 125);
        Assert.That(_ink.IsDrawing, Is.False);
        Assert.That(_ink.Count, Is.EqualTo(1));
    }

    [Test]
    public void A_shaky_tap_inside_the_slop_does_not_draw()
    {
        Send(InputKind.Down, 100, 100);
        Send(InputKind.Drag, 102, 102); // |dx| + |dy| = 4 < 5
        Assert.That(_ink.IsDrawing, Is.False);
        Send(InputKind.Drag, 103, 102); // 5: now it's a drag
        Assert.That(_ink.IsDrawing, Is.True);
    }

    [Test]
    public void The_stroke_uses_the_pens_colour_width_and_arrow()
    {
        var red = new InkPen(Color.Red, 9, Arrow: true);
        Send(InputKind.Down, 100, 100);
        var withArrow = Send(InputKind.Drag, 300, 100, pen: red);
        Assert.That(_ink.Color, Is.EqualTo(Color.Red));
        Assert.That(withArrow.Height, Is.GreaterThan(9), "the arrowhead widens the stroke's area");
    }

    [Test]
    public void A_middle_button_press_presses_in_but_never_draws()
    {
        Send(InputKind.Down, 100, 100, MouseButtons.Middle);
        Assert.That(_p.Press, Is.EqualTo(1));
        Send(InputKind.Drag, 300, 300);
        Assert.That(_ink.IsDrawing, Is.False);
    }

    [Test]
    public void A_right_click_is_a_tap()
    {
        Send(InputKind.Down, 100, 100, MouseButtons.Right);
        Assert.That(_tapped, Is.True);
        Send(InputKind.Drag, 102, 101, MouseButtons.Right);
        Send(InputKind.Up, 102, 101, MouseButtons.Right);
        Assert.That(_ink.Count, Is.Zero);
    }

    [Test]
    public void Dragging_with_the_right_button_draws_a_rectangle_between_the_corners([Values] bool rightButton)
    {
        var button = rightButton ? MouseButtons.Right : MouseButtons.Left;
        Send(InputKind.Down, 50, 60, button);
        Send(InputKind.Drag, 100, 90, button);
        Send(InputKind.Drag, 200, 160, button);
        Send(InputKind.Up, 200, 160, button);
        Assert.That(_ink.IsDrawing, Is.False);

        using var picture = new Bitmap(300, 300);
        using (var g = Graphics.FromImage(picture)) _ink.Draw(g, new RectangleF(0, 0, 300, 300));
        Assert.That(picture.GetPixel(200, 60).A > 128, Is.EqualTo(rightButton), "a corner the mouse never went to");
    }

    [TestCase(MouseButtons.Left, MouseButtons.Right)]
    [TestCase(MouseButtons.Right, MouseButtons.Left)]
    public void The_button_that_was_first_goes_on_drawing_when_the_other_is_clicked(MouseButtons first, MouseButtons other)
    {
        Send(InputKind.Down, 100, 100, first);
        Send(InputKind.Drag, 200, 200, first);
        Send(InputKind.Down, 200, 200, other);
        Send(InputKind.Up, 200, 200, other);
        Assert.That(_ink.IsDrawing, Is.True);
        Send(InputKind.Up, 200, 200, first);
        Assert.That(_ink.IsDrawing, Is.False);
        Assert.That(_ink.Count, Is.EqualTo(1));
    }

    [Test]
    public void A_real_click_presses_in_without_a_tap_sound()
    {
        Send(InputKind.InteractDown, 100, 100);
        Assert.That(_tapped, Is.False);
        Assert.That(_p.Press, Is.EqualTo(1));
        Send(InputKind.InteractUp, 100, 100);
        Assert.That(_p.Held, Is.False);
    }

    [Test]
    public void Clicks_on_the_toolbar_change_nothing()
    {
        Send(InputKind.PassThroughDown, 100, 100);
        Assert.That(_tapped, Is.False);
        Assert.That(_p.Press, Is.Zero);
    }

    [Test]
    public void Cancelling_mid_stroke_finishes_the_stroke_and_lets_go()
    {
        Send(InputKind.Down, 100, 100);
        Send(InputKind.Drag, 200, 100);
        _p.CancelPress(_ink, 1000);
        Assert.That(_ink.IsDrawing, Is.False);
        Assert.That(_p.Held, Is.False);
        Send(InputKind.Drag, 300, 100);
        Assert.That(_ink.Count, Is.EqualTo(1), "no new stroke after cancelling");
    }

    [Test]
    public void Changing_monitor_mid_press_stops_drawing_from_the_old_point()
    {
        Send(InputKind.Down, 100, 100);
        _p.MonitorChanged();
        Send(InputKind.Drag, 300, 300);
        Assert.That(_ink.IsDrawing, Is.False);
        Assert.That(_p.GripX, Is.Null);
    }

    [Test]
    public void The_grip_starts_where_it_belongs_then_follows_the_cursor_smoothly()
    {
        _p.Settle(500, 1920, Frame);
        Assert.That(_p.GripX, Is.EqualTo(ArmGeometry.GripTargetX(500, 1920)));

        double target = ArmGeometry.GripTargetX(900, 1920);
        _p.Settle(900, 1920, Frame);
        Assert.That(_p.GripX, Is.GreaterThan(ArmGeometry.GripTargetX(500, 1920)).And.LessThan(target), "eases, doesn't jump");
        SettleFully(900);
        Assert.That(_p.GripX!.Value, Is.EqualTo(target).Within(0.5));
    }

    [Test]
    public void Easing_does_not_depend_on_the_frame_rate()
    {
        var at120 = new PointerController();
        var at60 = new PointerController();
        at120.Settle(0, 1920, Frame);
        at60.Settle(0, 1920, Frame);
        for (int i = 0; i < 60; i++)
        {
            at120.Settle(1000, 1920, 1 / 120.0);
            at120.Settle(1000, 1920, 1 / 120.0);
            at60.Settle(1000, 1920, 1 / 60.0);
        }
        Assert.That(at120.GripX!.Value, Is.EqualTo(at60.GripX!.Value).Within(1e-6));
    }

    [Test]
    public void Reset_returns_to_rest()
    {
        Send(InputKind.Down, 100, 100);
        _p.Settle(500, 1920, Frame);
        _p.Reset();
        Assert.That(_p.Press, Is.Zero);
        Assert.That(_p.Held, Is.False);
        Assert.That(_p.GripX, Is.Null);
    }

    [Test]
    public void The_hand_springs_back_over_several_frames_not_at_once()
    {
        Send(InputKind.Down, 100, 100);
        Send(InputKind.Up, 100, 100);
        _p.Settle(500, 1920, Frame);
        Assert.That(_p.Press, Is.InRange(0.7, 0.95), "after one frame");
        double before = _p.Press;
        _p.Settle(500, 1920, Frame);
        Assert.That(_p.Press, Is.InRange(0.5, before - 0.01), "after two");
        Assert.That(SettleFully(), Is.InRange(15, 60), "and settles within half a second");
    }

    [Test]
    public void The_hand_stays_pressed_for_as_long_as_a_real_click_is_held()
    {
        Send(InputKind.InteractDown, 100, 100);
        for (int i = 0; i < 100; i++) _p.Settle(500, 1920, Frame);
        Assert.That(_p.Held, Is.True);
        Assert.That(_p.Press, Is.EqualTo(1));
    }
}
