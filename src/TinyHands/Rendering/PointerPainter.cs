using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace TinyHands;

/// The user's choices for how a hand is drawn: with a shadow, and on a bamboo cane instead of its own stick.
internal readonly record struct HandLook(bool Shadow, bool Bamboo);

/// Draws a frame into a surface: clears the changed area, then draws the ink and the pointer
/// (a hand on a stick, or the laser dot) on top. Used only on the render thread.
internal sealed class PointerPainter : IDisposable
{
    // TileFlipXY stops GDI+ smearing the picture's edge pixels when it draws part of a scaled image.
    private readonly ImageAttributes _attrs = new();

    // The cane, drawn once per width: every frame then only copies part of it.
    private Bitmap? _bamboo;
    private float _bambooWidth;

    public PointerPainter() => _attrs.SetWrapMode(WrapMode.TileFlipXY);

    public void Dispose()
    {
        _attrs.Dispose();
        _bamboo?.Dispose();
    }

    /// Redraws the `dirty` part of a surface with its ink but no pointer, and shows it.
    public void RenderInk(Surface surface, RectangleF dirty) => Render(surface, dirty, null, null, default);

    /// Redraws the `dirty` part of a surface and shows it.
    public void Render(Surface surface, RectangleF dirty, Pose? pose, HandAsset? hand, HandLook look)
    {
        var g = surface.G;
        var clip = Rectangle.Intersect(Rectangle.FromLTRB(
            (int)Math.Floor(dirty.Left), (int)Math.Floor(dirty.Top),
            (int)Math.Ceiling(dirty.Right), (int)Math.Ceiling(dirty.Bottom)), new Rectangle(Point.Empty, surface.Size));
        if (clip.Width <= 0 || clip.Height <= 0)
        {
            return;
        }

        g.SetClip(clip);
        g.ResetTransform();
        g.CompositingMode = CompositingMode.SourceCopy; // clearing must replace pixels, not blend over them
        g.Clear(Color.Transparent);
        g.CompositingMode = CompositingMode.SourceOver;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        surface.Ink.Draw(g, clip);
        if (pose != null)
        {
            DrawPointer(g, pose, hand, look, surface.Size);
        }
        g.ResetTransform();
        g.ResetClip();
        g.Flush(FlushIntention.Sync);
        surface.Present(clip);
    }

    /// Draws the pointer for a pose. `monitor` is the size of the surface it is on.
    public void DrawPointer(Graphics g, Pose pose, HandAsset? hand, HandLook look, Size monitor)
    {
        if (pose.Laser || hand == null)
        {
            DrawLaser(g, pose);
        }
        else
        {
            DrawArm(g, pose, hand, look, monitor);
        }
    }

    private static void DrawLaser(Graphics g, Pose p)
    {
        float r = p.Radius, glow = r * Tuning.LaserGlow;
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(p.Cursor.X - glow, p.Cursor.Y - glow, glow * 2, glow * 2);
            using var brush = new PathGradientBrush(path)
            {
                CenterColor = Color.FromArgb(150, PointerStyles.Red),
                SurroundColors = new[] { Color.FromArgb(0, PointerStyles.Red) },
                Blend = new Blend
                {
                    Factors = new[] { 0f, 0.25f, 0.7f, 1f },
                    Positions = new[] { 0f, 0.4f, 0.75f, 1f },
                },
            };
            g.FillPath(brush, path);
        }
        using (var dot = new SolidBrush(PointerStyles.Red))
        {
            g.FillEllipse(dot, p.Cursor.X - r, p.Cursor.Y - r, r * 2, r * 2);
        }
        float core = r * 0.45f; // a pale hot spot in the middle, like a real laser
        using (var hot = new SolidBrush(Color.FromArgb(242, 255, 219, 209)))
        {
            g.FillEllipse(hot, p.Cursor.X - core, p.Cursor.Y - core, core * 2, core * 2);
        }
    }

    /// Draws the hand picture bent to the pose: the hand part is drawn at its true size, and the
    /// stick part is stretched to the pose's stick length, so one picture fits any reach.
    private void DrawArm(Graphics g, Pose p, HandAsset hand, HandLook look, Size monitor)
    {
        // Scale the picture once for the resting hand size; per-frame drawing then only shrinks it slightly.
        var shape = hand.Shape;
        var (img, shadow, pad) = hand.Display(shape.PictureHeight(p.RestHandHeight));
        float dw = img.Width, dh = img.Height;
        float handTop = (float)(shape.HandTop * dh), wrist = (float)(shape.Wrist * dh), stickEnd = (float)(shape.StickEnd * dh);
        float stickX = (float)shape.StickX;

        // Picture coordinates to the arm's local frame (origin at the grip, stick pointing up the -y axis):
        // hand rows [handTop, wrist] -> [-(stickLength + handPts), -stickLength]; stick rows [wrist, stickEnd] -> [-stickLength, 0].
        float MapX(float sx) => (sx / dw - stickX) * p.PictureWidth;
        float MapHandY(float sy) => -(p.StickLength + p.HandHeight) + (sy - handTop) / (wrist - handTop) * p.HandHeight;
        float MapStickY(float sy) => -p.StickLength + (sy - wrist) / Math.Max(1, stickEnd - wrist) * p.StickLength;

        g.InterpolationMode = InterpolationMode.Bilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        // Draw only the columns that hold the stick or the hand; the rest of the picture is
        // transparent, and skipping it makes a frame about four times cheaper at 4K.
        float stickL = Math.Max(0, (float)shape.StickMinX * dw - 2), stickR = Math.Min(dw, (float)shape.StickMaxX * dw + 2);
        float handL = Math.Max(0, (float)shape.HandMinX * dw - 2), handR = Math.Min(dw, (float)shape.HandMaxX * dw + 3);

        if (look.Shadow)
        {
            g.ResetTransform();
            g.TranslateTransform(p.GripX + p.ShadowX, p.GripY + p.ShadowY);
            g.RotateTransform(p.Degrees);
            Portion(g, shadow, pad, handL - pad, handR + pad, handTop - pad, wrist, MapX, MapHandY);
            Portion(g, shadow, pad, stickL - pad, stickR + pad, wrist, stickEnd + pad, MapX, MapStickY);
        }

        g.ResetTransform();
        g.TranslateTransform(p.GripX, p.GripY);
        g.RotateTransform(p.Degrees);
        if (!look.Bamboo) Portion(g, img, 0, stickL, stickR, wrist, stickEnd, MapX, MapStickY);
        Portion(g, img, 0, handL, handR, handTop, wrist, MapX, MapHandY);
        if (look.Bamboo) DrawBamboo(g, p, hand.StickInCuff, monitor);
        g.ResetTransform();
    }

    /// Draws a bamboo cane where the picture's stick would be. It isn't stretched to the stick's
    /// length like the picture is, or its joints would slide about: it hangs from inside the cuff at a
    /// fixed scale, and whatever isn't needed is cut off at the grip, below the screen's edge.
    private void DrawBamboo(Graphics g, Pose p, double stickInCuff, Size monitor)
    {
        float press = p.HandHeight / p.RestHandHeight; // a pressed hand is drawn slightly smaller
        float width = Math.Max(4, MathF.Round((float)Tuning.BambooWidth * p.RestHandHeight));
        int longest = (int)(1.3 * Math.Sqrt((double)monitor.Width * monitor.Width + (double)monitor.Height * monitor.Height));
        if (_bamboo == null || _bambooWidth != width || _bamboo.Height < longest)
        {
            _bamboo?.Dispose();
            _bamboo = Bamboo.Draw(width, longest);
            _bambooWidth = width;
        }
        float half = _bamboo.Width * press / 2;
        float top = -(p.StickLength + (float)stickInCuff * p.HandHeight + 1); // covers what shows of the picture's own stick
        var src = new RectangleF(0, 0, _bamboo.Width, Math.Min(_bamboo.Height, -top / press));
        g.DrawImage(_bamboo, [new(-half, top), new(half, top), new(-half, top + src.Height * press)], src, GraphicsUnit.Pixel, _attrs);
    }

    /// Draws the source rectangle [x0,x1]x[y0,y1] (in display-image coordinates, shifted by
    /// `offset` inside `image`) to where the two maps place it in the arm's local frame.
    private void Portion(Graphics g, Bitmap image, float offset, float x0, float x1, float y0, float y1,
        Func<float, float> mapX, Func<float, float> mapY)
    {
        var dest = new[]
        {
            new PointF(mapX(x0), mapY(y0)),
            new PointF(mapX(x1), mapY(y0)),
            new PointF(mapX(x0), mapY(y1)),
        };
        var src = new RectangleF(x0 + offset, y0 + offset, x1 - x0, y1 - y0);
        g.DrawImage(image, dest, src, GraphicsUnit.Pixel, _attrs);
    }
}

/// Collects how long frames take, for one line in the log each time the pointer turns off.
internal sealed class FrameTimes
{
    private int _count;
    private double _totalMs, _maxMs;

    public void Time(Action draw)
    {
        long start = Stopwatch.GetTimestamp();
        draw();
        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        _count++;
        _totalMs += ms;
        _maxMs = Math.Max(_maxMs, ms);
    }

    /// A one-line summary since the last call, or null if nothing was drawn.
    public string? TakeSummary()
    {
        string? summary = _count == 0 ? null
            : FormattableString.Invariant($"rendered {_count} frames, avg {_totalMs / _count:0.00} ms, max {_maxMs:0.00} ms");
        _count = 0;
        _totalMs = _maxMs = 0;
        return summary;
    }
}
