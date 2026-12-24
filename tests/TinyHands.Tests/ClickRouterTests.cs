namespace TinyHands.Tests;

public class ClickRouterTests
{
    private const MouseButtons Left = MouseButtons.Left, Right = MouseButtons.Right, Middle = MouseButtons.Middle;
    private ClickRouter _r = null!;
    private InputEvent? _last;

    [SetUp]
    public void NewRouter() => _r = new ClickRouter();

    private bool Down(MouseButtons b, bool suspended = false, bool interact = false, bool overUi = false) =>
        _r.Down(b, 10, 20, suspended, interact, overUi, out _last);

    private bool Up(MouseButtons b) => _r.Up(b, 30, 40, out _last);

    [Test]
    public void Plain_click_is_swallowed_and_reported_as_a_tap()
    {
        Assert.That(Down(Left), Is.True);
        Assert.That(_last, Is.EqualTo(new InputEvent(InputKind.Down, 10, 20, Left)));
        Assert.That(Up(Left), Is.True);
        Assert.That(_last, Is.EqualTo(new InputEvent(InputKind.Up, 30, 40, Left)));
    }

    [Test]
    public void Right_and_middle_clicks_are_swallowed_too()
    {
        Assert.That(Down(Right), Is.True);
        Assert.That(_last!.Value.Button, Is.EqualTo(Right));
        Assert.That(Up(Right), Is.True);
        Assert.That(Down(Middle), Is.True);
        Assert.That(Up(Middle), Is.True);
    }

    [Test]
    public void Moving_with_a_swallowed_left_press_draws_and_stops_after_release()
    {
        Assert.That(_r.Move(1, 1), Is.Null);
        Down(Left);
        Assert.That(_r.Move(5, 6), Is.EqualTo(new InputEvent(InputKind.Drag, 5, 6, Left)));
        Up(Left);
        Assert.That(_r.Move(7, 8), Is.Null);
    }

    [Test]
    public void Moving_with_a_swallowed_right_press_draws_too()
    {
        Down(Right);
        Assert.That(_r.DrawingHeld, Is.True);
        Assert.That(_r.Move(5, 6), Is.EqualTo(new InputEvent(InputKind.Drag, 5, 6, Right)));
        Up(Right);
        Assert.That(_r.Move(7, 8), Is.Null);
    }

    [Test]
    public void Moving_with_a_middle_press_does_not_draw()
    {
        Down(Middle);
        Assert.That(_r.Move(5, 6), Is.Null);
    }

    [Test]
    public void Moving_with_a_right_press_that_went_to_the_app_does_not_draw()
    {
        Down(Right, interact: true);
        Assert.That(_r.Move(5, 6), Is.Null);
    }

    [Test]
    public void Alt_or_click_through_lets_the_click_reach_the_app()
    {
        Assert.That(Down(Left, interact: true), Is.False);
        Assert.That(_last!.Value.Kind, Is.EqualTo(InputKind.InteractDown));
        Assert.That(_r.Move(5, 6), Is.Null); // a real drag, not ink
        Assert.That(Up(Left), Is.False);
        Assert.That(_last!.Value.Kind, Is.EqualTo(InputKind.InteractUp));
    }

    [TestCase(false, false, false)]
    [TestCase(false, true, true, Description = "Alt clicks for real")]
    [TestCase(true, false, true)]
    [TestCase(true, true, false, Description = "Alt draws")]
    public void Alt_does_the_opposite_of_what_clicks_do_now(bool clickThrough, bool alt, bool goesThrough)
    {
        Assert.That(ClickRouter.GoesThrough(clickThrough, alt, altClicks: true, altDraws: true), Is.EqualTo(goesThrough));
    }

    [Test]
    public void Alt_changes_nothing_when_it_is_switched_off([Values] bool clickThrough, [Values] bool alt)
    {
        Assert.That(ClickRouter.GoesThrough(clickThrough, alt, altClicks: false, altDraws: false), Is.EqualTo(clickThrough));
    }

    [Test]
    public void Clicks_on_the_toolbar_or_taskbar_go_through()
    {
        Assert.That(Down(Left, overUi: true), Is.False);
        Assert.That(_last!.Value.Kind, Is.EqualTo(InputKind.PassThroughDown));
        Assert.That(Up(Left), Is.False);
        Assert.That(_last, Is.Null);
    }

    [Test]
    public void While_a_menu_is_open_everything_goes_through_unreported()
    {
        Assert.That(Down(Left, suspended: true, interact: true, overUi: true), Is.False);
        Assert.That(_last, Is.Null);
        Assert.That(Up(Left), Is.False);
        Assert.That(_last, Is.Null);
    }

    [Test]
    public void Menu_open_wins_over_alt_and_alt_wins_over_toolbar()
    {
        Down(Left, suspended: true, interact: true);
        Assert.That(_last, Is.Null);
        Up(Left);
        Down(Left, interact: true, overUi: true);
        Assert.That(_last!.Value.Kind, Is.EqualTo(InputKind.InteractDown));
    }

    [Test]
    public void A_release_whose_press_came_before_the_pointer_went_on_goes_through()
    {
        Assert.That(Up(Left), Is.False);
        Assert.That(_last, Is.Null);
    }

    [Test]
    public void A_release_follows_its_press_even_if_alt_changes_in_between()
    {
        // pressed as a tap, Alt pressed before release: the release must still be swallowed
        Assert.That(Down(Left), Is.True);
        Assert.That(Up(Left), Is.True);

        // pressed with Alt, released without: the app saw the press, so it must see the release
        Assert.That(Down(Left, interact: true), Is.False);
        Assert.That(Up(Left), Is.False);
    }

    [Test]
    public void Buttons_are_tracked_independently()
    {
        Assert.That(Down(Left), Is.True);
        Assert.That(Down(Right, interact: true), Is.False);
        Assert.That(Up(Right), Is.False);
        Assert.That(_last!.Value.Kind, Is.EqualTo(InputKind.InteractUp));
        Assert.That(Up(Left), Is.True);
        Assert.That(_last!.Value.Kind, Is.EqualTo(InputKind.Up));
    }

    [Test]
    public void Reset_forgets_held_buttons()
    {
        Down(Left);
        _r.Reset();
        Assert.That(_r.Move(5, 5), Is.Null, "no drag after reset");
        Assert.That(Up(Left), Is.False);
    }

    [Test]
    public void Reset_forgets_a_real_click_in_progress()
    {
        Down(Left, interact: true);
        _r.Reset();
        Up(Left);
        Assert.That(_last, Is.Null);
    }

    [Test]
    public void A_real_click_is_reported_once()
    {
        Down(Left, interact: true);
        Up(Left);
        Up(Left);
        Assert.That(_last, Is.Null, "a second release belongs to no press");
    }

    [TestCase(Left)]
    [TestCase(Right)]
    public void Clicks_that_go_through_say_which_button_and_where(MouseButtons button)
    {
        Down(button, interact: true);
        Assert.That(_last, Is.EqualTo(new InputEvent(InputKind.InteractDown, 10, 20, button)));
        Up(button);
        Assert.That(_last, Is.EqualTo(new InputEvent(InputKind.InteractUp, 30, 40, button)));
        Down(button, overUi: true);
        Assert.That(_last, Is.EqualTo(new InputEvent(InputKind.PassThroughDown, 10, 20, button)));
    }
}
