namespace TinyHands;

/// The colour, thickness and arrowhead setting for ink drawn right now, and whether it is a highlighter.
internal readonly record struct InkPen(Color Color, float Width, bool Arrow, bool Highlighter = false);

/// What the pointer is doing from one frame to the next: how far it is pressed in, whether a
/// button is held, where the stick's grip is easing toward, and turning a held drag into ink.
///
/// Pure logic with no windows. The overlay feeds it input events already converted to the
/// current monitor's own pixels, and reads <see cref="Press"/> and <see cref="GripX"/> to pose the hand.
internal sealed class PointerController
{
    private PointF? _downPoint; // where the button that draws went down, while it is held
    private MouseButtons _drawingButton; // that button: left for a line, right for a rectangle

    /// 0 at rest, 1 pressed all the way in. Jumps to 1 on a press and eases back after release.
    public double Press { get; private set; }

    /// A button is down (a tap, or a real click passed through with Alt).
    public bool Held { get; private set; }

    /// Where along the bottom edge the stick is held, in monitor pixels. Null until the first frame.
    public double? GripX { get; private set; }

    /// Turning the pointer on: start from rest.
    public void Reset()
    {
        Press = 0;
        Held = false;
        _downPoint = null;
        GripX = null;
    }

    /// The pointer moved to another monitor: a stroke and a grip position belong to the old one.
    public void MonitorChanged()
    {
        _downPoint = null;
        GripX = null;
    }

    /// Click-through was turned on mid-press, or the pointer is turning off: let go without drawing more.
    public void CancelPress(Ink ink, long now)
    {
        Held = false;
        _downPoint = null;
        ink.End(now);
    }

    /// Applies one input event, in monitor pixels. Strokes begin, grow and end in `ink`.
    /// Returns the area of ink that changed; `tapped` says whether to play the tap sound.
    public RectangleF Handle(InputEvent e, Ink ink, InkPen pen, long now, out bool tapped)
    {
        tapped = false;
        switch (e.Kind)
        {
            case InputKind.Down:
                Press = 1;
                Held = true;
                tapped = true;
                if (_downPoint == null && e.Button is MouseButtons.Left or MouseButtons.Right) // the first one held draws
                {
                    _downPoint = new PointF(e.X, e.Y);
                    _drawingButton = e.Button;
                }
                return RectangleF.Empty;

            case InputKind.Drag when _downPoint is { } start:
                var point = new PointF(e.X, e.Y);
                if (!ink.IsDrawing)
                {
                    if (Tuning.IsWithinTapSlop(start, point))
                    {
                        return RectangleF.Empty; // still a tap, not a drag
                    }
                    ink.Color = pen.Color;
                    ink.Begin(start, pen.Width, pen.Highlighter, rectangle: _drawingButton == MouseButtons.Right);
                }
                return ink.Extend(point, pen.Arrow);

            case InputKind.Up:
                Held = false;
                if (e.Button == _drawingButton)
                {
                    _downPoint = null;
                    ink.End(now);
                }
                return RectangleF.Empty;

            case InputKind.InteractDown: // a real click: the hand presses, but no tap sound and no ink
                Press = 1;
                Held = true;
                return RectangleF.Empty;

            case InputKind.InteractUp:
                Held = false;
                return RectangleF.Empty;

            default:
                return RectangleF.Empty;
        }
    }

    /// Moves the grip toward where it belongs for this cursor and lets a released press spring
    /// back. `dt` is the time since the last frame in seconds. Returns true while either is still
    /// moving, so the render loop keeps drawing frames.
    public bool Settle(double cursorX, double monitorWidth, double dt)
    {
        double target = ArmGeometry.GripTargetX(cursorX, monitorWidth);
        GripX = GripX is { } grip ? grip + (target - grip) * Tuning.Ease(Tuning.GripFollow, dt) : target;
        if (!Held)
        {
            Press -= Press * Tuning.Ease(Tuning.PressRelease, dt);
            if (Press < 0.002)
            {
                Press = 0; // close enough: snap to rest, so the loop can stop drawing frames
            }
        }
        return Math.Abs(target - GripX.Value) > 0.5 || Press > 0;
    }
}
