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

/// Spots a double tap of Shift on its own: two quick, clean presses with nothing else in between.
/// It only learns whether a key is Shift or not, never which other key it was.
internal sealed class ShiftTapDetector
{
    public const long TapMaxMs = 300; // Shift held at most this long
    public const long GapMaxMs = 350; // from the first release to the second press

    private bool _down;
    private bool _dirty;
    private long _downAt;
    private long _lastTap = long.MinValue;

    public void Reset()
    {
        _down = false;
        _dirty = false;
        _lastTap = long.MinValue;
    }

    /// Any other key press or mouse click cancels a tap in progress.
    public void OtherInput()
    {
        _dirty = true;
        _lastTap = long.MinValue;
    }

    /// <returns>True when this event completes a double tap.</returns>
    public bool Key(bool isShift, bool up, long now)
    {
        if (!isShift)
        {
            if (!up) OtherInput();
            return false;
        }
        if (!up)
        {
            if (!_down) // ignore auto-repeat
            {
                _down = true;
                _dirty = false;
                _downAt = now;
            }
            return false;
        }
        if (!_down)
        {
            return false;
        }
        _down = false;
        bool cleanTap = !_dirty && now - _downAt < TapMaxMs;
        if (!cleanTap)
        {
            _lastTap = long.MinValue;
            return false;
        }
        if (_lastTap != long.MinValue && _downAt - _lastTap < GapMaxMs)
        {
            _lastTap = long.MinValue;
            return true;
        }
        _lastTap = now;
        return false;
    }
}
