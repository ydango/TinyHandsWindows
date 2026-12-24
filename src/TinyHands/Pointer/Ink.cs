using System.Drawing.Drawing2D;

namespace TinyHands;

/// Freehand strokes and rectangles drawn on the overlay. Finished strokes wait, then fade out.
/// Used only on the render thread.
internal sealed class Ink
{
    private sealed class Stroke
    {
        public readonly List<PointF> Points = new(); // for a rectangle, only two opposite corners
        public bool Rectangle; // never has an arrowhead
        public readonly long Number = Interlocked.Increment(ref _drawn); // higher is newer, on any monitor
        public Color Color;
        public float Width;
        public bool Arrow;
        public bool Highlighter; // see-through, square-ended, and never has an arrowhead
        public long EndedAt = -1; // ms tick; -1 while drawing
        public RectangleF Bounds;
        public float Opacity = 1;
    }

    private static long _drawn;
    private readonly List<Stroke> _strokes = new();
    private Stroke? _current;

    public Color Color = PointerStyles.Purple;
    public bool IsDrawing => _current != null;
    public int Count => _strokes.Count;

    /// Tells which of several monitors has the newest stroke: the one where this is highest. 0 without strokes.
    public long Newest => _strokes.Count == 0 ? 0 : _strokes[^1].Number;

    /// Whether a finished stroke is waiting to fade or fading. `fadeSeconds` is as in <see cref="Tick"/>.
    public bool IsFading(double fadeSeconds) => fadeSeconds > 0 && _strokes.Any(s => s.EndedAt >= 0);

    public void Begin(PointF p, float width, bool highlighter = false, bool rectangle = false)
    {
        _current = new Stroke { Color = Color, Width = width, Highlighter = highlighter, Rectangle = rectangle };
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
        return Change(s =>
        {
            if (s.Rectangle)
            {
                s.Points.RemoveRange(1, s.Points.Count - 1);
                s.Points.Add(p);
                return;
            }
            var last = s.Points[^1];
            if (Math.Abs(p.X - last.X) + Math.Abs(p.Y - last.Y) >= 1.5f)
            {
                s.Points.Add(p);
            }
            s.Arrow = arrow && !s.Highlighter;
        });
    }

    /// Redraws the whole stroke being drawn with this pen: Ctrl or Shift went down or up partway through.
    public RectangleF SetPen(InkPen pen)
    {
        if (_current is not { } c)
        {
            return RectangleF.Empty;
        }
        bool arrow = pen.Arrow && !pen.Highlighter && !c.Rectangle;
        if (c.Color == pen.Color && c.Width == pen.Width && c.Highlighter == pen.Highlighter && c.Arrow == arrow)
        {
            return RectangleF.Empty;
        }
        return Change(s =>
        {
            s.Color = pen.Color;
            s.Width = pen.Width;
            s.Highlighter = pen.Highlighter;
            s.Arrow = arrow;
        });
    }

    /// Changes the stroke being drawn; returns the area to repaint, where it was and where it is now.
    private RectangleF Change(Action<Stroke> change)
    {
        var before = _current!.Bounds;
        change(_current);
        UpdateBounds(_current);
        before.Include(_current.Bounds);
        return before;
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
            area.Include(s.Bounds);
        }
        _strokes.Clear();
        _current = null;
        return area;
    }

    /// The same strokes in an ink of their own, so that <see cref="BringBack"/> can undo a <see cref="Clear"/>.
    public Ink Copy()
    {
        var copy = new Ink();
        copy._strokes.AddRange(_strokes);
        return copy;
    }

    /// Puts cleared strokes back, whole again and with their full time before they fade. Returns the area to repaint.
    public RectangleF BringBack(Ink cleared, long now)
    {
        var area = RectangleF.Empty;
        foreach (var s in cleared._strokes)
        {
            s.EndedAt = now;
            s.Opacity = 1;
            area.Include(s.Bounds);
        }
        _strokes.InsertRange(0, cleared._strokes); // they are older than anything drawn since
        return area;
    }

    /// Takes away the newest stroke, even one still being drawn. Returns the area to repaint.
    public RectangleF RemoveNewest()
    {
        if (_strokes.Count == 0)
        {
            return RectangleF.Empty;
        }
        var newest = _strokes[^1];
        _strokes.RemoveAt(_strokes.Count - 1);
        if (newest == _current) _current = null;
        return newest.Bounds;
    }

    /// Advances fades; returns the area that changed. Finished strokes stay for `fadeSeconds`
    /// (at least half a second) before they fade; 0 keeps them until they are cleared.
    public RectangleF Tick(long now, double fadeSeconds)
    {
        if (fadeSeconds <= 0)
        {
            return RectangleF.Empty;
        }
        double delay = Math.Max(0.5, fadeSeconds) * 1000;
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
            area.Include(s.Bounds);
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
            if (s.Highlighter)
            {
                // One see-through path, so a stroke that crosses itself doesn't get darker there.
                using var marker = new Pen(Color.FromArgb((int)(255 * Tuning.HighlighterOpacity * s.Opacity), s.Color), s.Width) { LineJoin = LineJoin.Round };
                g.DrawPath(marker, path);
                continue;
            }
            g.TranslateTransform(1f, 1.5f);
            using (var shadow = Shapes.RoundPen(Color.FromArgb((int)(46 * s.Opacity), 0, 0, 0), s.Width + 1.5f))
            {
                g.DrawPath(shadow, path);
            }
            g.ResetTransform();
            using var pen = Shapes.RoundPen(Color.FromArgb((int)(255 * s.Opacity), s.Color), s.Width);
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
        if (s.Rectangle)
        {
            // Never quite flat: GDI+ draws nothing for a rectangle without width or height.
            path.AddRectangle(new RectangleF(Math.Min(pts[0].X, pts[1].X), Math.Min(pts[0].Y, pts[1].Y),
                Math.Max(0.01f, Math.Abs(pts[1].X - pts[0].X)), Math.Max(0.01f, Math.Abs(pts[1].Y - pts[0].Y))));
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
