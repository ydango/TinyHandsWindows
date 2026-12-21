namespace TinyHand;

/// The landmarks of a hand-on-a-stick picture, as fractions of its height (y) or width (x).
internal readonly record struct HandShape(
    double Aspect, double HandTop, double Tip, double Wrist, double RodEnd,
    double TipX, double RodX, double HandMinX, double HandMaxX, double RodMinX, double RodMaxX);

/// Where and how to draw the pointer for one frame, in the monitor's own pixels (y down).
internal sealed class Pose
{
    public required string Key;
    public required RectangleF Box;
    public bool Laser;
    public PointF Cursor;
    public float Radius;
    public float GripX, GripY, Degrees, RodLen, HandPts, WidthPts, ShadowX, ShadowY;
}

/// The pointer's geometry, kept free of windows and drawing so it can be tested.
/// The stick is held below the bottom edge of the monitor, to the right of the cursor, and is
/// turned and lengthened so the fingertip lands exactly on the cursor.
internal static class ArmGeometry
{
    /// Where the hand on the stick is held: follows the cursor, 30% of the width to its right.
    public static double GripTargetX(double cursorX, double width) =>
        Math.Clamp(cursorX + 0.30 * width, width * 0.15, width * 1.05);

    /// Sizes follow the monitor's shorter side, so portrait and landscape monitors match.
    public static float SizeBase(float width, float height) => Math.Min(width, height);

    public static float InkWidth(float width, float height) => Math.Max(3, SizeBase(width, height) * 0.0055f);

    public static Pose Laser(PointF cursor, float width, float height, double size, double press)
    {
        float s = SizeBase(width, height);
        float r = (float)(Math.Max(6, s * 0.0058 * size / 0.13) * (1 + 0.2 * press));
        float glow = r * 3.4f;
        return new Pose
        {
            Key = FormattableString.Invariant($"L{cursor.X:0.0},{cursor.Y:0.0},{r:0.00}"),
            Box = RectangleF.FromLTRB(cursor.X - glow - 2, cursor.Y - glow - 2, cursor.X + glow + 2, cursor.Y + glow + 2),
            Laser = true,
            Cursor = cursor,
            Radius = r,
        };
    }

    public static Pose Hand(HandShape a, PointF cursor, float gripX, float width, float height, double size, double press, bool shadow)
    {
        float S = SizeBase(width, height);
        float gripY = height + 0.12f * S;
        // Math below is in a y-up frame (as on the Mac): positive dy means the cursor is above the grip.
        double dx = cursor.X - gripX;
        double dy = gripY - cursor.Y;
        double reach = Math.Sqrt(dx * dx + dy * dy);
        double aimAngle = Math.Atan2(dy, dx);

        double handPts = size * S * (1 - 0.06 * press);
        double scale = handPts / (a.Wrist - a.HandTop);
        double widthPts = scale * a.Aspect;
        double handTipPts = (a.Wrist - a.Tip) * scale;
        double tipOffX = (a.TipX - a.RodX) * widthPts;
        double along = Math.Sqrt(Math.Max(0, reach * reach - tipOffX * tipOffX));
        double rodLen = Math.Max(0.05 * S, along - handTipPts);
        double tipAngle = Math.Atan2(rodLen + handTipPts, tipOffX);
        double rotation = aimAngle - tipAngle; // counter-clockwise, y-up

        double lift = 0.06 * S * (1 - 0.8 * press);
        float shadowX = shadow ? (float)(lift * 0.6) : 0;
        float shadowY = shadow ? (float)lift : 0;
        float degrees = (float)(-rotation * 180 / Math.PI); // GDI+ rotates clockwise in y-down

        // bounding box: the hand's and the stick's local rectangles, rotated, at the grip and at the shadow offset
        float pad = (float)Math.Max(8, handPts / 25);
        double cos = Math.Cos(rotation), sin = Math.Sin(rotation);
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        void AddRect(double l, double r, double t, double b)
        {
            foreach (var (lx, ly) in new[] { (l, t), (r, t), (l, b), (r, b) })
            {
                // rotate a y-down local point by the y-down angle (-rotation)
                float rx = (float)(lx * cos + ly * sin);
                float ry = (float)(-lx * sin + ly * cos);
                foreach (var (ox, oy) in new[] { (0f, 0f), (shadowX, shadowY) })
                {
                    float x = gripX + rx + ox, y = gripY + ry + oy;
                    minX = Math.Min(minX, x); minY = Math.Min(minY, y);
                    maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
                }
            }
        }
        AddRect((a.HandMinX - a.RodX) * widthPts - pad, (a.HandMaxX - a.RodX) * widthPts + pad, -(rodLen + handPts) - pad, -rodLen + pad);
        AddRect((a.RodMinX - a.RodX) * widthPts - pad, (a.RodMaxX - a.RodX) * widthPts + pad, -rodLen - pad, pad);

        return new Pose
        {
            Key = FormattableString.Invariant($"H{rotation:0.0000},{rodLen:0.0},{handPts:0.0},{gripX:0.0},{lift:0.0}"),
            Box = RectangleF.FromLTRB(minX, minY, maxX, maxY),
            GripX = gripX,
            GripY = gripY,
            Degrees = degrees,
            RodLen = (float)rodLen,
            HandPts = (float)handPts,
            WidthPts = (float)widthPts,
            ShadowX = shadowX,
            ShadowY = shadowY,
        };
    }
}
