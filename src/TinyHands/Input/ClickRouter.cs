namespace TinyHands;

/// Decides, for each mouse button event while the pointer is on, whether the click reaches the
/// app underneath or is swallowed and becomes a tap. Pure logic: InputHook feeds it from the
/// low-level hook. A button's release always follows what its press did, so an app never sees
/// a release without its press (or the other way round).
internal sealed class ClickRouter
{
    private const int Buttons = 5; // left, right, middle, X1, X2

    private readonly bool[] _swallowed = new bool[Buttons];
    private readonly bool[] _interact = new bool[Buttons];

    public void Reset()
    {
        Array.Clear(_swallowed);
        Array.Clear(_interact);
    }

    /// Alt does the opposite of what clicks do now. While they are taps, it clicks for real, if `altClicks`.
    /// While they go through, it taps and draws, if `altDraws`.
    public static bool GoesThrough(bool clickThrough, bool alt, bool altClicks, bool altDraws) =>
        clickThrough ? !(alt && altDraws) : alt && altClicks;

    /// <param name="suspended">One of our menus is open: everything goes through, unreported.</param>
    /// <param name="interact">A click for real, as <see cref="GoesThrough"/> decides: it goes through, and the hand presses.</param>
    /// <param name="overPassThrough">The press is on our toolbar or the taskbar.</param>
    /// <returns>True to swallow the event.</returns>
    public bool Down(int button, int x, int y, bool suspended, bool interact, bool overPassThrough, out InputEvent? report)
    {
        report = null;
        if (suspended)
        {
            return false;
        }
        if (interact)
        {
            _interact[button] = true;
            report = new InputEvent(InputKind.InteractDown, x, y, button == 0);
            return false;
        }
        if (overPassThrough)
        {
            report = new InputEvent(InputKind.PassThroughDown, x, y, button == 0);
            return false;
        }
        _swallowed[button] = true;
        report = new InputEvent(InputKind.Down, x, y, button == 0);
        return true;
    }

    /// <returns>True to swallow the event.</returns>
    public bool Up(int button, int x, int y, out InputEvent? report)
    {
        report = null;
        if (_swallowed[button])
        {
            _swallowed[button] = false;
            report = new InputEvent(InputKind.Up, x, y, button == 0);
            return true;
        }
        if (_interact[button])
        {
            _interact[button] = false;
            report = new InputEvent(InputKind.InteractUp, x, y, button == 0);
        }
        return false; // includes a release whose press happened before the pointer came on
    }

    /// The left button is down on a press we swallowed: a tap, or a stroke being drawn.
    public bool LeftHeld => _swallowed[0];

    /// Mouse moves always go through; while a swallowed left press is held they also draw.
    public InputEvent? Move(int x, int y) => LeftHeld ? new InputEvent(InputKind.Drag, x, y, true) : null;
}
