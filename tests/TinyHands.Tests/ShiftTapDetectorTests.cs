namespace TinyHands.Tests;

public class ShiftTapDetectorTests
{
    private ShiftTapDetector _d = null!;

    [SetUp]
    public void NewDetector() => _d = new ShiftTapDetector();

    private bool ShiftDown(long t) => _d.Key(isShift: true, up: false, t);
    private bool ShiftUp(long t) => _d.Key(isShift: true, up: true, t);
    private bool OtherDown(long t) => _d.Key(isShift: false, up: false, t);
    private bool OtherUp(long t) => _d.Key(isShift: false, up: true, t);

    /// A tap that starts at `t` and lasts `hold` ms; returns whether it completed a double tap.
    private bool Tap(long t, long hold = 80)
    {
        Assert.That(ShiftDown(t), Is.False);
        return ShiftUp(t + hold);
    }

    [Test]
    public void Two_quick_clean_taps_toggle()
    {
        Assert.That(Tap(0), Is.False);
        Assert.That(Tap(200), Is.True);
    }

    [Test]
    public void A_single_tap_does_nothing()
    {
        Assert.That(Tap(0), Is.False);
    }

    [Test]
    public void Holding_shift_too_long_is_not_a_tap()
    {
        Assert.That(Tap(0, hold: ShiftTapDetector.TapMaxMs + 50), Is.False);
        Assert.That(Tap(500), Is.False);
    }

    [Test]
    public void Too_long_a_gap_between_taps_starts_over()
    {
        long second = 80 + ShiftTapDetector.GapMaxMs + 10;
        Assert.That(Tap(0), Is.False);
        Assert.That(Tap(second), Is.False);
        Assert.That(Tap(second + 200), Is.True); // ...but that second tap counts as a new first
    }

    [Test]
    public void Typing_capital_letters_never_toggles()
    {
        // Shift+A, then Shift+B, quickly
        ShiftDown(0); OtherDown(30); OtherUp(60);
        Assert.That(ShiftUp(90), Is.False);
        ShiftDown(150); OtherDown(180); OtherUp(200);
        Assert.That(ShiftUp(220), Is.False);
    }

    [Test]
    public void A_key_between_two_taps_cancels()
    {
        Assert.That(Tap(0), Is.False);
        OtherDown(120);
        Assert.That(Tap(200), Is.False);
    }

    [Test]
    public void A_mouse_click_between_two_taps_cancels()
    {
        Assert.That(Tap(0), Is.False);
        _d.OtherInput();
        Assert.That(Tap(200), Is.False);
    }

    [Test]
    public void Releasing_another_key_does_not_cancel()
    {
        Assert.That(Tap(0), Is.False);
        OtherUp(120); // e.g. letting go of a key pressed before the first tap
        Assert.That(Tap(200), Is.True);
    }

    [Test]
    public void Shift_auto_repeat_is_ignored()
    {
        ShiftDown(0); ShiftDown(30); ShiftDown(60);
        Assert.That(ShiftUp(90), Is.False);
        Assert.That(Tap(200), Is.True);
    }

    [Test]
    public void A_triple_tap_toggles_once_and_a_fourth_tap_starts_a_new_pair()
    {
        Assert.That(Tap(0), Is.False);
        Assert.That(Tap(200), Is.True);
        Assert.That(Tap(400), Is.False);
        Assert.That(Tap(600), Is.True);
    }

    [Test]
    public void A_release_without_a_press_is_ignored()
    {
        Assert.That(ShiftUp(0), Is.False);
        Assert.That(Tap(100), Is.False);
        Assert.That(Tap(300), Is.True);
    }

    [Test]
    public void Reset_forgets_a_pending_first_tap()
    {
        Assert.That(Tap(0), Is.False);
        _d.Reset();
        Assert.That(Tap(200), Is.False);
        Assert.That(Tap(400), Is.True, "and both taps after it count");
    }

    [Test]
    public void Reset_while_shift_is_down_forgets_that_press()
    {
        ShiftDown(1000);
        _d.Reset();
        Assert.That(ShiftUp(1080), Is.False);
        Assert.That(Tap(1200), Is.False, "the first tap, not the second");
    }

    [Test]
    public void Other_keys_never_toggle_by_themselves()
    {
        Assert.That(OtherDown(0) || OtherUp(50), Is.False);
        Tap(100);
        Assert.That(OtherDown(250) || OtherUp(300), Is.False);
    }

    [Test]
    public void Shift_taps_while_drawing_never_toggle()
    {
        _d.Key(isShift: true, up: false, 0, drawing: true);
        Assert.That(_d.Key(isShift: true, up: true, 80, drawing: true), Is.False);
        _d.Key(isShift: true, up: false, 200, drawing: true);
        Assert.That(_d.Key(isShift: true, up: true, 280, drawing: true), Is.False);
    }

    [Test]
    public void Letting_go_of_shift_just_after_a_stroke_is_not_a_tap()
    {
        _d.Key(isShift: true, up: false, 0, drawing: true);
        Assert.That(ShiftUp(100), Is.False);
        Assert.That(Tap(200), Is.False, "the first clean tap, not the second");
        Assert.That(Tap(400), Is.True);
    }
}
