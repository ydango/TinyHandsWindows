namespace TinyHands;

/// Decides, for each mouse button event while the pointer is on, whether the click reaches the
/// app underneath or is swallowed and becomes a tap. Pure logic: InputHook feeds it from the
/// low-level hook. A button's release always follows what its press did, so an app never sees
/// a release without its press (or the other way round).
internal sealed class ClickRouter
{
    // The buttons that are down now, by what their press did.
    private MouseButtons _swallowed;
    private MouseButtons _interact;

    public void Reset() => _swallowed = _interact = MouseButtons.None;

    /// Alt does the opposite of what clicks do now. While they are taps, it clicks for real, if `altClicks`.
    /// While they go through, it taps and draws, if `altDraws`.
    public static bool GoesThrough(bool clickThrough, bool alt, bool altClicks, bool altDraws) =>
        clickThrough ? !(alt && altDraws) : alt && altClicks;

    /// <param name="suspended">One of our menus is open: everything goes through, unreported.</param>
    /// <param name="interact">A click for real, as <see cref="GoesThrough"/> decides: it goes through, and the hand presses.</param>
    /// <param name="overPassThrough">The press is on our toolbar or the taskbar.</param>
    /// <returns>True to swallow the event.</returns>
    public bool Down(MouseButtons button, int x, int y, bool suspended, bool interact, bool overPassThrough, out InputEvent? report)
    {
        report = null;
        if (suspended)
        {
            return false;
        }
        if (interact)
        {
            _interact |= button;
            report = new InputEvent(InputKind.InteractDown, x, y, button);
            return false;
        }
        if (overPassThrough)
        {
            report = new InputEvent(InputKind.PassThroughDown, x, y, button);
            return false;
        }
        _swallowed |= button;
        report = new InputEvent(InputKind.Down, x, y, button);
        return true;
    }

    /// <returns>True to swallow the event.</returns>
    public bool Up(MouseButtons button, int x, int y, out InputEvent? report)
    {
        report = null;
        if (_swallowed.HasFlag(button))
        {
            _swallowed &= ~button;
            report = new InputEvent(InputKind.Up, x, y, button);
            return true;
        }
        if (_interact.HasFlag(button))
        {
            _interact &= ~button;
            report = new InputEvent(InputKind.InteractUp, x, y, button);
        }
        return false; // includes a release whose press happened before the pointer came on
    }

    /// The left or right button is down on a press we swallowed: a tap, or something being drawn.
    public bool DrawingHeld => HeldToDraw != MouseButtons.None;

    private MouseButtons HeldToDraw => _swallowed & (MouseButtons.Left | MouseButtons.Right);

    /// Mouse moves always go through; while a swallowed left or right press is held they also draw.
    public InputEvent? Move(int x, int y) => DrawingHeld ? new InputEvent(InputKind.Drag, x, y, HeldToDraw) : null;
}
