using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace TinyHand;

/// Draws a frame into a surface: clears the changed area, then draws the ink and the pointer
/// (a hand on a stick, or the laser dot) on top. Used only on the render thread.
internal sealed class PointerPainter
{
    // TileFlipXY stops GDI+ smearing the picture's edge pixels when it draws part of a scaled image.
    private readonly ImageAttributes _attrs = new();

    public PointerPainter() => _attrs.SetWrapMode(WrapMode.TileFlipXY);

    /// Redraws the `dirty` part of a surface and shows it.
    public void Render(Surface surface, RectangleF dirty, Pose? pose, HandAsset? hand)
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
            DrawPointer(g, pose, hand, surface.Size);
        }
        g.ResetTransform();
        g.ResetClip();
        g.Flush(FlushIntention.Sync);
        surface.Present(clip);
    }

    /// Draws the pointer for a pose. `monitor` is the size of the surface it is on.
    public void DrawPointer(Graphics g, Pose pose, HandAsset? hand, Size monitor)
    {
        if (pose.Laser || hand == null)
        {
            DrawLaser(g, pose);
        }
        else
        {
            DrawArm(g, pose, hand, monitor);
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
    private void DrawArm(Graphics g, Pose p, HandAsset hand, Size monitor)
    {
        // Scale the picture once for the resting hand size; per-frame drawing then only shrinks it slightly.
        double restHeight = Settings.Current.PointerSize * ArmGeometry.SizeBase(monitor.Width, monitor.Height) / (hand.Wrist - hand.HandTop);
        var (img, shadow, pad) = hand.Display(restHeight);
        float dw = img.Width, dh = img.Height;
        float handTop = (float)(hand.HandTop * dh), wrist = (float)(hand.Wrist * dh), stickEnd = (float)(hand.StickEnd * dh);
        float stickX = (float)hand.StickX;

        // Picture coordinates to the arm's local frame (origin at the grip, stick pointing up the -y axis):
        // hand rows [handTop, wrist] -> [-(stickLength + handPts), -stickLength]; stick rows [wrist, stickEnd] -> [-stickLength, 0].
        float MapX(float sx) => (sx / dw - stickX) * p.PictureWidth;
        float MapHandY(float sy) => -(p.StickLength + p.HandHeight) + (sy - handTop) / (wrist - handTop) * p.HandHeight;
        float MapStickY(float sy) => -p.StickLength + (sy - wrist) / Math.Max(1, stickEnd - wrist) * p.StickLength;

        g.InterpolationMode = InterpolationMode.Bilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        // Draw only the columns that hold the stick or the hand; the rest of the picture is
        // transparent, and skipping it makes a frame about four times cheaper at 4K.
        float stickL = Math.Max(0, (float)hand.StickMinX * dw - 2), stickR = Math.Min(dw, (float)hand.StickMaxX * dw + 2);
        float handL = Math.Max(0, (float)hand.HandMinX * dw - 2), handR = Math.Min(dw, (float)hand.HandMaxX * dw + 3);

        if (Settings.Current.ShowShadow)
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
        Portion(g, img, 0, stickL, stickR, wrist, stickEnd, MapX, MapStickY);
        Portion(g, img, 0, handL, handR, handTop, wrist, MapX, MapHandY);
        g.ResetTransform();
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
