namespace TinyHands;

/// The numbers that decide how the pointer looks and feels. If the hand "feels off", start here.
///
/// Sizes are fractions of the main monitor's shorter side (see <see cref="ArmGeometry.SizeBase"/>),
/// so the pointer suits a 1080p laptop or a 4K screen, and stays the same size on every monitor.
internal static class Tuning
{
    // ---- where the stick is held ----

    /// The grip sits this far to the right of the cursor (fraction of the monitor's width), so the
    /// stick leans in from the lower right like a presenter standing beside the screen.
    public const double GripLead = 0.30;

    /// The grip never goes further left than this, or further right than this (fractions of the width).
    public const double GripMinX = 0.15, GripMaxX = 1.05;

    /// The grip is held this far below the bottom edge, so the stick's end is never seen.
    public const float GripBelowEdge = 0.12f;

    /// The stick never gets shorter than this, even with the cursor right at the bottom edge.
    public const double MinStickLength = 0.05;

    // ---- the hand ----

    /// The pointer size setting's default. The laser dot scales relative to it.
    public const double DefaultPointerSize = 0.13;

    /// The bamboo cane's thickness (fraction of the hand's height).
    public const double BambooWidth = 0.135;

    /// A full press makes the hand this much smaller, as if pushed into the screen.
    public const double PressShrink = 0.06;

    /// The shadow is offset this far down from the hand at rest (fraction of the size base)...
    public const double ShadowLift = 0.06;

    /// ...this fraction of that offset sideways...
    public const double ShadowSideways = 0.6;

    /// ...and a full press takes away this fraction of the lift, so the hand meets its shadow.
    public const double ShadowLiftPressed = 0.8;

    /// The shadow's darkness, 0 to 1.
    public const float ShadowOpacity = 0.30f;

    // ---- the laser dot ----

    /// The dot's radius at the default pointer size (fraction of the size base), and its minimum in pixels.
    public const double LaserRadius = 0.0058;
    public const double LaserMinRadius = 6;

    /// A full press makes the dot this much bigger.
    public const double LaserPressGrow = 0.2;

    /// The soft red glow around the dot, as a multiple of the dot's radius.
    public const float LaserGlow = 3.4f;

    // ---- ink ----

    /// A medium line's thickness (fraction of the size base), and the minimum for any line in pixels.
    public const float InkWidth = 0.0055f;
    public const float InkMinWidth = 3;

    /// The highlighter: how wide it is (fraction of the size base), and its minimum in pixels.
    public const float HighlighterWidth = 0.016f;
    public const float HighlighterMinWidth = 20;

    /// The highlighter's yellow, and how much it covers what is underneath (0 to 1): enough to
    /// show on a white page, little enough to read black text through.
    public static readonly Color HighlighterColor = Color.FromArgb(255, 230, 0);
    public const float HighlighterOpacity = 0.42f;

    /// How long a stroke takes to fade out once its wait is over (the wait is a user setting).
    public const double InkFadeMs = 600;

    /// The arrowhead's length as a multiple of the line's thickness, and its minimum in pixels.
    public const float ArrowHeadScale = 3.2f;
    public const float ArrowHeadMin = 14;

    // ---- motion ----

    /// How quickly the stick's grip follows the cursor sideways: the fraction of the remaining
    /// distance covered every 1/120 s. Lower is lazier.
    public const double GripFollow = 0.08;

    /// How quickly a press springs back after the button is released (same units as GripFollow).
    public const double PressRelease = 0.18;

    /// A press has to move this far (|dx| + |dy|, in pixels) before it starts drawing, so a tap
    /// with a slightly shaky hand stays a tap.
    private const float TapSlop = 5;

    public static bool IsWithinTapSlop(PointF down, PointF now) =>
        Math.Abs(now.X - down.X) + Math.Abs(now.Y - down.Y) < TapSlop;

    /// Frame-rate independent easing: given the fraction to move per 1/120 s, the fraction to move
    /// for a frame that took `dt` seconds. Two 120 Hz frames move exactly as far as one 60 Hz frame.
    public static double Ease(double perTick, double dt) => 1 - Math.Pow(1 - perTick, dt * 120);

    // ---- frame loop ----

    /// After the cursor stops, keep drawing at full frame rate this long before dropping to the
    /// idle tick, so the hand finishes settling smoothly.
    public const long StillAfterMs = 500;

    /// While the pointer is on but nothing moves, look for cursor movement this often.
    public const uint IdleTickMs = 100;

    /// How often to put our windows back on top and look for moved taskbars.
    public const long ChoresEveryMs = 1000;

    /// How often to look for an open Search, Start or other system pop-up. Quicker than anyone can open one and click it.
    public const long PopupCheckMs = 100;

    /// Once the mouse has been still this long, let the sound output go to sleep, and with it the PC.
    public const long SoundSleepsAfterMs = 5 * 60 * 1000;
}
