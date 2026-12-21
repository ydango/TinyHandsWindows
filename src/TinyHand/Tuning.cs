namespace TinyHand;

/// The numbers that decide how the pointer looks and feels. If the hand "feels off", start here.
internal static class Tuning
{
    // ---- motion ----

    /// After the cursor stops, keep drawing at full frame rate this long before dropping to the
    /// 100 ms idle tick, so the hand finishes settling smoothly.
    public const long StillAfterMs = 500;

    /// How quickly the stick's grip follows the cursor sideways: the fraction of the remaining
    /// distance covered every 1/120 s. Lower is lazier.
    public const double GripFollow = 0.08;

    /// How quickly a press springs back after the button is released (same units as GripFollow).
    public const double PressRelease = 0.18;

    /// A press has to move this far (|dx| + |dy|, in pixels) before it starts drawing, so a tap
    /// with a slightly shaky hand stays a tap.
    public const float TapSlop = 5;

    public static bool IsWithinTapSlop(PointF down, PointF now) =>
        Math.Abs(now.X - down.X) + Math.Abs(now.Y - down.Y) < TapSlop;

    /// Frame-rate independent easing: given the fraction to move per 1/120 s, the fraction to move
    /// for a frame that took `dt` seconds. Two 120 Hz frames move exactly as far as one 60 Hz frame.
    public static double Ease(double perTick, double dt) => 1 - Math.Pow(1 - perTick, dt * 120);

    // ---- laser dot ----

    /// The soft red glow around the laser dot, as a multiple of the dot's radius.
    public const float LaserGlow = 3.4f;
}
