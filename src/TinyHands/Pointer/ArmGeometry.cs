namespace TinyHands;

/// The landmarks of a hand-on-a-stick picture, as fractions of its height (y) or width (x).
/// The picture is upright: fingertip at the top, the stick running down to a wider handle.
internal readonly record struct HandShape(
    double Aspect,      // width / height
    double HandTop,     // just above the fingertip
    double Tip,         // the fingertip's row
    double Wrist,       // where the hand meets the stick
    double StickEnd,    // where the stick meets the handle
    double TipX,        // the fingertip's column
    double StickX,      // the stick's centre column
    double HandMinX, double HandMaxX,     // the hand's left and right edges
    double StickMinX, double StickMaxX)   // the stick's left and right edges
{
    /// How tall the whole picture is when its hand (top to wrist) is `handHeight` tall.
    public double PictureHeight(double handHeight) => handHeight / (Wrist - HandTop);
}

/// Where and how to draw the pointer for one frame, in the monitor's own pixels (y down).
internal sealed class Pose
{
    /// Changes whenever the drawing would; a frame whose key matches the last one draws nothing.
    public required string Key;

    /// Everything this pose draws, shadow included: the area to redraw when it moves away.
    public required RectangleF Box;

    public bool Laser;
    public PointF Cursor;   // laser only
    public float Radius;    // laser only

    // Hand only. The arm is drawn in its own frame: origin at the grip, stick pointing up.
    public float GripX, GripY, Degrees, StickLength, HandHeight, PictureWidth, ShadowX, ShadowY;
    public float RestHandHeight; // the hand's height when not pressed
}

/// The pointer's geometry, kept free of windows and drawing so it can be tested.
///
/// The stick is held below the bottom edge of the monitor, to the right of the cursor, and is
/// turned and lengthened every frame so the fingertip lands exactly on the cursor. All sizes are
/// fractions of <see cref="SizeBase"/>; the numbers themselves live in <see cref="Tuning"/>.
internal static class ArmGeometry
{
    /// Where along the bottom edge the stick should be held for this cursor.
    public static double GripTargetX(double cursorX, double width) =>
        Math.Clamp(cursorX + Tuning.GripLead * width, width * Tuning.GripMinX, width * Tuning.GripMaxX);

    /// What sizes are measured against, in pixels: the main monitor's shorter side, whichever monitor
    /// the pointer is on, so the hand doesn't grow and shrink as it crosses between them. Where
    /// Windows' display scaling differs, it is scaled the way windows and text are.
    public static float SizeBase(Size mainMonitor, uint mainDpi, uint dpi) =>
        Math.Min(mainMonitor.Width, mainMonitor.Height) * (float)dpi / mainDpi;

    /// `thickness` is a multiple of the medium line, from <see cref="LineThickness.Scale"/>.
    public static float InkWidth(float sizeBase, float thickness = 1) => Math.Max(Tuning.InkMinWidth, sizeBase * Tuning.InkWidth * thickness);

    public static float HighlighterWidth(float sizeBase) => Math.Max(Tuning.HighlighterMinWidth, sizeBase * Tuning.HighlighterWidth);

    public static Pose Laser(PointF cursor, float sizeBase, double pointerSize, double press)
    {
        double atDefaultSize = sizeBase * Tuning.LaserRadius * pointerSize / Tuning.DefaultPointerSize;
        float radius = (float)(Math.Max(Tuning.LaserMinRadius, atDefaultSize) * (1 + Tuning.LaserPressGrow * press));
        float reach = radius * Tuning.LaserGlow + 2;
        return new Pose
        {
            Key = FormattableString.Invariant($"L{cursor.X:0.0},{cursor.Y:0.0},{radius:0.00}"),
            Box = RectangleF.FromLTRB(cursor.X - reach, cursor.Y - reach, cursor.X + reach, cursor.Y + reach),
            Laser = true,
            Cursor = cursor,
            Radius = radius,
        };
    }

    /// Poses a hand picture with the given landmarks so its fingertip touches `cursor`.
    /// `pointerSize` is the hand's height as a fraction of the size base; `press` runs from 0 to 1.
    public static Pose Hand(HandShape shape, PointF cursor, float gripX, float monitorHeight, float sizeBase,
        double pointerSize, double press, bool shadow)
    {
        float gripY = monitorHeight + Tuning.GripBelowEdge * sizeBase;

        // The angles below are worked out y-up, as in the macOS original: positive dy means the
        // cursor is above the grip, and positive angles turn counter-clockwise.
        double dx = cursor.X - gripX;
        double dy = gripY - cursor.Y;
        double reach = Math.Sqrt(dx * dx + dy * dy);
        double aimAngle = Math.Atan2(dy, dx);

        // Scale the picture so the hand (fingertip row to wrist) is the requested height.
        double restHandHeight = pointerSize * sizeBase;
        double handHeight = restHandHeight * (1 - Tuning.PressShrink * press);
        double scale = shape.PictureHeight(handHeight);
        double pictureWidth = scale * shape.Aspect;
        double tipAboveWrist = (shape.Wrist - shape.Tip) * scale;
        double tipSideways = (shape.TipX - shape.StickX) * pictureWidth; // the fingertip is rarely right above the stick

        // Stretch the stick so grip-to-fingertip equals grip-to-cursor, then turn the whole arm
        // so the fingertip, not the stick, points at the cursor.
        double along = Math.Sqrt(Math.Max(0, reach * reach - tipSideways * tipSideways));
        double stickLength = Math.Max(Tuning.MinStickLength * sizeBase, along - tipAboveWrist);
        double tipAngle = Math.Atan2(stickLength + tipAboveWrist, tipSideways);
        double rotation = aimAngle - tipAngle;

        double lift = Tuning.ShadowLift * sizeBase * (1 - Tuning.ShadowLiftPressed * press);
        float shadowX = shadow ? (float)(lift * Tuning.ShadowSideways) : 0;
        float shadowY = shadow ? (float)lift : 0;
        float degrees = (float)(-rotation * 180 / Math.PI); // GDI+ turns clockwise on a y-down screen

        // The redraw box: the hand's and the stick's rectangles in the arm's own frame, turned and
        // placed at the grip, once for the picture and once for its shadow.
        float pad = (float)Math.Max(8, handHeight / 25);
        double cos = Math.Cos(rotation), sin = Math.Sin(rotation);
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        void AddRect(double l, double r, double t, double b)
        {
            foreach (var (lx, ly) in new[] { (l, t), (r, t), (l, b), (r, b) })
            {
                float rx = (float)(lx * cos + ly * sin); // turned by -rotation, the y-down angle
                float ry = (float)(-lx * sin + ly * cos);
                foreach (var (ox, oy) in new[] { (0f, 0f), (shadowX, shadowY) })
                {
                    float x = gripX + rx + ox, y = gripY + ry + oy;
                    minX = Math.Min(minX, x); minY = Math.Min(minY, y);
                    maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
                }
            }
        }
        AddRect((shape.HandMinX - shape.StickX) * pictureWidth - pad, (shape.HandMaxX - shape.StickX) * pictureWidth + pad,
            -(stickLength + handHeight) - pad, -stickLength + pad);
        double halfCane = Tuning.BambooWidth / 2 * handHeight; // the cane may be wider than the picture's own stick
        AddRect(Math.Min((shape.StickMinX - shape.StickX) * pictureWidth, -halfCane) - pad,
            Math.Max((shape.StickMaxX - shape.StickX) * pictureWidth, halfCane) + pad,
            -stickLength - pad, pad);

        return new Pose
        {
            Key = FormattableString.Invariant($"H{rotation:0.0000},{stickLength:0.0},{handHeight:0.0},{gripX:0.0},{lift:0.0}"),
            Box = RectangleF.FromLTRB(minX, minY, maxX, maxY),
            GripX = gripX,
            GripY = gripY,
            Degrees = degrees,
            StickLength = (float)stickLength,
            HandHeight = (float)handHeight,
            RestHandHeight = (float)restHandHeight,
            PictureWidth = (float)pictureWidth,
            ShadowX = shadowX,
            ShadowY = shadowY,
        };
    }
}
