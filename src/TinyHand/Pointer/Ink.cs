using System.Drawing.Drawing2D;

namespace TinyHand;

/// Freehand strokes drawn on the overlay. Finished strokes wait, then fade out.
/// Used only on the render thread.
internal sealed class Ink
{
    private sealed class Stroke
    {
        public readonly List<PointF> Points = new();
        public Color Color;
        public float Width;
        public bool Arrow;
        public long EndedAt = -1; // ms tick; -1 while drawing
        public RectangleF Bounds;
        public float Opacity = 1;
    }

    private readonly List<Stroke> _strokes = new();
    private Stroke? _current;

    public Color Color = PointerStyles.Purple;
    public bool IsDrawing => _current != null;
    public int Count => _strokes.Count;
    public bool IsFading => _strokes.Any(s => s.EndedAt >= 0 && FadeDelayMs > 0);

    private static double FadeDelayMs => Settings.Current.FadeSeconds <= 0 ? 0 : Math.Max(0.5, Settings.Current.FadeSeconds) * 1000;

    public void Begin(PointF p, float width)
    {
        _current = new Stroke { Color = Color, Width = width };
        _current.Points.Add(p);
        _strokes.Add(_current);
        UpdateBounds(_current);
    }

    /// Returns the area that needs repainting.
    public RectangleF Extend(PointF p, bool arrow)
    {
        if (_current == null)
        {
            return RectangleF.Empty;
        }
        var before = _current.Bounds;
        var last = _current.Points[^1];
        if (Math.Abs(p.X - last.X) + Math.Abs(p.Y - last.Y) >= 1.5f)
        {
            _current.Points.Add(p);
        }
        _current.Arrow = arrow;
        UpdateBounds(_current);
        return RectangleF.Union(before, _current.Bounds);
    }

    public RectangleF SetArrow(bool arrow)
    {
        if (_current == null || _current.Arrow == arrow)
        {
            return RectangleF.Empty;
        }
        var before = _current.Bounds;
        _current.Arrow = arrow;
        UpdateBounds(_current);
        return RectangleF.Union(before, _current.Bounds);
    }

    public void End(long now)
    {
        if (_current == null)
        {
            return;
        }
        _current.EndedAt = now;
        _current = null;
    }

    public RectangleF Clear()
    {
        var area = RectangleF.Empty;
        foreach (var s in _strokes)
        {
            area = area.IsEmpty ? s.Bounds : RectangleF.Union(area, s.Bounds);
        }
        _strokes.Clear();
        _current = null;
        return area;
    }

    /// Advances fades; returns the area that changed.
    public RectangleF Tick(long now)
    {
        double delay = FadeDelayMs;
        if (delay <= 0)
        {
            return RectangleF.Empty;
        }
        var area = RectangleF.Empty;
        for (int i = _strokes.Count - 1; i >= 0; i--)
        {
            var s = _strokes[i];
            if (s.EndedAt < 0)
            {
                continue;
            }
            double t = (now - s.EndedAt - delay) / Tuning.InkFadeMs;
            if (t <= 0)
            {
                continue;
            }
            area = area.IsEmpty ? s.Bounds : RectangleF.Union(area, s.Bounds);
            if (t >= 1)
            {
                _strokes.RemoveAt(i);
                continue;
            }
            s.Opacity = (float)(1 - t * t); // ease in
        }
        return area;
    }

    public void Draw(Graphics g, RectangleF clip)
    {
        foreach (var s in _strokes)
        {
            if (!s.Bounds.IntersectsWith(clip) || s.Opacity <= 0)
            {
                continue;
            }
            using var path = BuildPath(s);
            g.TranslateTransform(1f, 1.5f);
            using (var shadow = new Pen(Color.FromArgb((int)(46 * s.Opacity), 0, 0, 0), s.Width + 1.5f)
            { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.DrawPath(shadow, path);
            }
            g.ResetTransform();
            using var pen = new Pen(Color.FromArgb((int)(255 * s.Opacity), s.Color), s.Width)
            { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawPath(pen, path);
        }
    }

    private static GraphicsPath BuildPath(Stroke s)
    {
        var path = new GraphicsPath();
        var pts = s.Points;
        if (pts.Count == 1)
        {
            path.AddLine(pts[0], new PointF(pts[0].X + 0.01f, pts[0].Y));
            return path;
        }
        // Midpoint quadratic smoothing, written as cubic Béziers.
        var start = pts[0];
        for (int i = 1; i < pts.Count; i++)
        {
            var c = pts[i - 1];
            var end = new PointF((pts[i - 1].X + pts[i].X) / 2, (pts[i - 1].Y + pts[i].Y) / 2);
            var c1 = new PointF(start.X + 2f / 3 * (c.X - start.X), start.Y + 2f / 3 * (c.Y - start.Y));
            var c2 = new PointF(end.X + 2f / 3 * (c.X - end.X), end.Y + 2f / 3 * (c.Y - end.Y));
            path.AddBezier(start, c1, c2, end);
            start = end;
        }
        path.AddLine(start, pts[^1]);

        if (s.Arrow)
        {
            AddHead(path, pts, ArrowHeadSize(s.Width));
        }
        return path;
    }

    // Aims the head along the last stretch of the stroke, so a wobble at the very end doesn't twist it.
    private static void AddHead(GraphicsPath path, List<PointF> pts, float size)
    {
        var end = pts[^1];
        var back = pts[0];
        for (int i = pts.Count - 1; i >= 0; i--)
        {
            if (Dist(end, pts[i]) >= size * 1.2f)
            {
                back = pts[i];
                break;
            }
        }
        float length = Dist(end, back);
        if (length <= 1)
        {
            return;
        }
        float head = Math.Min(size, length * 0.8f);
        double angle = Math.Atan2(end.Y - back.Y, end.X - back.X);
        const double spread = Math.PI / 7;
        foreach (var side in new[] { -1, 1 })
        {
            double a = angle + Math.PI + side * spread;
            path.StartFigure();
            path.AddLine(end, new PointF(end.X + (float)(Math.Cos(a) * head), end.Y + (float)(Math.Sin(a) * head)));
        }
    }

    private static float ArrowHeadSize(float lineWidth) => Math.Max(Tuning.ArrowHeadMin, lineWidth * Tuning.ArrowHeadScale);

    private static float Dist(PointF a, PointF b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static void UpdateBounds(Stroke s)
    {
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var p in s.Points)
        {
            minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y);
            maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y);
        }
        float pad = s.Width + 4 + (s.Arrow ? ArrowHeadSize(s.Width) : 0);
        s.Bounds = RectangleF.FromLTRB(minX - pad, minY - pad, maxX + pad, maxY + pad);
    }
}
