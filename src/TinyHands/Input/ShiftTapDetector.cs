namespace TinyHands;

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

    /// <param name="drawing">The left or right button is held. Shift switches pens then, so it is not a tap.</param>
    /// <returns>True when this event completes a double tap.</returns>
    public bool Key(bool isShift, bool up, long now, bool drawing = false)
    {
        bool doubleTap = Track(isShift, up, now);
        if (drawing)
        {
            OtherInput();
            return false;
        }
        return doubleTap;
    }

    private bool Track(bool isShift, bool up, long now)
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
