namespace TinyHand;

/// Decides, for each mouse button event while the pointer is on, whether the click reaches the
/// app underneath or is swallowed and becomes a tap. Pure logic: InputHook feeds it from the
/// low-level hook. A button's release always follows what its press did, so an app never sees
/// a release without its press (or the other way round).
internal sealed class ClickRouter
{
    public const int Buttons = 5; // left, right, middle, X1, X2

    private readonly bool[] _swallowed = new bool[Buttons];
    private readonly bool[] _interact = new bool[Buttons];
    private readonly bool[] _passing = new bool[Buttons];

    public bool LeftSwallowed => _swallowed[0];

    public void Reset()
    {
        Array.Clear(_swallowed);
        Array.Clear(_interact);
        Array.Clear(_passing);
    }

    /// <param name="suspended">One of our menus is open: everything goes through, unreported.</param>
    /// <param name="interact">Alt is held or click-through is on: the click goes through, and the hand presses.</param>
    /// <param name="overPassThrough">The press is on our toolbar or the taskbar.</param>
    /// <returns>True to swallow the event.</returns>
    public bool Down(int button, int x, int y, bool suspended, bool interact, bool overPassThrough, out InputEvent? report)
    {
        report = null;
        if (suspended)
        {
            _passing[button] = true;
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
            _passing[button] = true;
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
        _passing[button] = false;
        return false; // includes a release whose press happened before the pointer came on
    }

    /// Mouse moves always go through; while a swallowed left press is held they also draw.
    public InputEvent? Move(int x, int y) => _swallowed[0] ? new InputEvent(InputKind.Drag, x, y, true) : null;
}
