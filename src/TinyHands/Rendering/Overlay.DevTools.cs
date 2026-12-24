using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace TinyHands;

/// Ways to drive the overlay without hooks or a live cursor: for the unit tests and the
/// developer checks in Debug builds. Nothing here runs in normal use.
internal sealed partial class Overlay
{
    /// Renders one frame offscreen, through the same pose and drawing code as the live overlay,
    /// and returns the picture (premultiplied ARGB, transparent where nothing is drawn).
    internal static Bitmap RenderFrame(PointerStyle style, int w, int h, PointF cursor, double press = 0, Action<Ink>? ink = null)
    {
        using var o = Offscreen(style);
        using var surface = Surface.Offscreen(w, h);
        if (ink != null)
        {
            ink(surface.Ink);
            surface.Ink.Draw(surface.G, new RectangleF(0, 0, w, h));
        }
        o.DrawAt(surface, cursor, press);
        return (Bitmap)surface.Bitmap.Clone();
    }

    /// Moves the pointer from place to place, one frame for each, and returns the last frame. It draws a line on the first half
    /// of the way. Each frame redraws only what changed, as the live overlay does, or everything if `whole`.
    internal static Bitmap RenderMoves(PointerStyle style, int w, int h, IReadOnlyList<PointF> places, bool whole)
    {
        using var o = Offscreen(style);
        using var surface = Surface.Offscreen(w, h);
        o.UseAsMainMonitor(surface.Size);
        surface.Ink.Begin(places[0], ArmGeometry.InkWidth(o._sizeBase));
        for (int i = 0; i < places.Count; i++)
        {
            var place = places[i];
            var dirty = i < places.Count / 2 ? surface.Ink.Extend(place, arrow: true) : RectangleF.Empty;
            var pose = o.ComputePose(place, (float)ArmGeometry.GripTargetX(place.X, w), surface.Size, press: 0);
            dirty.Include(o.PoseChange(pose));
            o._painter.Render(surface, whole ? new RectangleF(0, 0, w, h) : dirty, pose, o._asset, Look);
        }
        return (Bitmap)surface.Bitmap.Clone();
    }

    /// The style actually in use after asking for one (a hand that fails to load falls back to the laser).
    internal static string EffectiveStyle(PointerStyle style)
    {
        using var o = Offscreen(style);
        return o._style.Id;
    }

    /// An overlay with no thread or windows, showing `style`.
    private static Overlay Offscreen(PointerStyle style)
    {
        var o = new Overlay(new SynchronizationContext());
        o.DoSetStyle(style);
        return o;
    }

    /// Sizes the pointer as on a single monitor of this size.
    private void UseAsMainMonitor(Size size) => _sizeBase = ArmGeometry.SizeBase(size, 96, 96);

    /// Draws the pointer with its fingertip on `cursor` and the grip where it settles. Returns the pose.
    private Pose DrawAt(Surface surface, PointF cursor, double press)
    {
        surface.G.SmoothingMode = SmoothingMode.AntiAlias;
        UseAsMainMonitor(surface.Size);
        var pose = ComputePose(cursor, (float)ArmGeometry.GripTargetX(cursor.X, surface.Size.Width), surface.Size, press);
        _painter.DrawPointer(surface.G, pose, _asset, Look, surface.Size);
        surface.G.ResetTransform();
        return pose;
    }

    /// Drives the real per-monitor windows with a simulated cursor (no hooks, no cursor hiding):
    /// draws on one monitor, moves to another, checks the ink stays, then clears, and undoes that and the drawing.
    public static List<string> MultiMonitorTest()
    {
        var log = new List<string>();
        var monitors = MonitorSurfaces.MonitorRects();
        log.Add($"monitors: {string.Join("  ", monitors)}");
        if (monitors.Count < 2)
        {
            log.Add("need two monitors");
            return log;
        }
        Settings.Current.FadeSeconds = 0; // keep strokes (not saved)
        using var o = new Overlay(new SynchronizationContext());
        o._monitors.RegisterWindowClass();
        o.DoSetStyle(Settings.Current.ChosenPointer());
        o._active = true;
        Point cursor = default;
        o._cursorOverride = () => cursor;
        void Pump(int ms)
        {
            var until = Environment.TickCount64 + ms;
            while (Environment.TickCount64 < until) { o.Frame(); Thread.Sleep(10); }
        }
        var all = o._monitors.All;
        string State() => $"windows={all.Count} current={o._monitors.Current?.Rect} strokes=[{string.Join(",", all.Select(s => s.Ink.Count))}]";

        foreach (var m in monitors)
        {
            cursor = new Point(m.X + m.Width / 2, m.Y + m.Height / 2);
            Pump(60);
            log.Add(FormattableString.Invariant($"  hand on {m.Width}x{m.Height}: {Settings.Current.PointerSize * o._sizeBase:0} px"));
        }

        var a = monitors[0];
        var b = monitors[1];
        void DrawOn(Rectangle m)
        {
            cursor = new Point(m.X + m.Width / 3, m.Y + m.Height / 2);
            Pump(60);
            o.Input.Inject(new InputEvent(InputKind.Down, cursor.X, cursor.Y, MouseButtons.Left));
            for (int i = 1; i <= 20; i++)
            {
                o.Input.Inject(new InputEvent(InputKind.Drag, cursor.X + i * 15, cursor.Y - i * 6, MouseButtons.Left));
            }
            o.Input.Inject(new InputEvent(InputKind.Up, cursor.X + 300, cursor.Y - 120, MouseButtons.Left));
            Pump(150);
        }
        int LinesOn(Rectangle m) => all.Where(s => s.Rect == m).Sum(s => s.Ink.Count);
        DrawOn(a);
        log.Add($"drew on A: {State()}");

        cursor = new Point(b.X + b.Width / 2, b.Y + b.Height / 2);
        Pump(300);
        log.Add($"moved to B: {State()}");
        bool kept = all.Any(s => s.Rect == a && s.Ink.Count == 1) && o._monitors.Current?.Rect == b;
        log.Add(kept ? "PASS ink stayed on A while the pointer is on B" : "FAIL ink on A was lost");

        cursor = new Point(a.X + a.Width / 2, a.Y + a.Height / 2);
        Pump(150);
        log.Add($"back to A: {State()}");

        o.DoClear();
        Pump(100);
        log.Add($"cleared: {State()}");
        log.Add(all.Count == 1 && all.All(s => s.Ink.Count == 0) ? "PASS clear removed ink everywhere" : "FAIL clear");

        DrawOn(a);
        DrawOn(b);
        DrawOn(a);
        o.DoClear();
        Pump(100);
        o.DoClear(); // nothing left to clear: undo still brings back what the first one took
        o.DoUndo();
        Pump(100);
        log.Add($"undid the clearing: {State()}");
        log.Add(LinesOn(a) == 2 && LinesOn(b) == 1 ? "PASS undo brought back the ink on both monitors" : "FAIL undo of clear");

        var left = new List<(int, int)>();
        for (int i = 0; i < 4; i++) // once more than there are lines
        {
            o.DoUndo();
            Pump(50);
            left.Add((LinesOn(a), LinesOn(b)));
        }
        log.Add($"undid the lines: {string.Join(" ", left)}");
        log.Add(left.SequenceEqual([(1, 1), (1, 0), (0, 0), (0, 0)]) && all.Count == 1
            ? "PASS undo took the lines away, newest first" : "FAIL undo of lines");

        o.DropStaleSurfaces();
        log.Add($"display change with same monitors: {State()}");
        o._monitors.DropAll();
        return log;
    }

#if DEVTOOLS
    /// Draws poses for a few cursor positions, plus an arrow stroke, into a PNG.
    public static void RenderTest(string path, PointerStyle style, int w, int h)
    {
        using var o = Offscreen(style);
        using var surface = Surface.Offscreen(w, h);
        var g = surface.G;
        var cursors = new[] { new PointF(w * 0.15f, h * 0.2f), new PointF(w * 0.5f, h * 0.45f), new PointF(w * 0.85f, h * 0.7f) };
        foreach (var c in cursors)
        {
            var pose = o.DrawAt(surface, c, 0);
            using var pen = new Pen(Color.FromArgb(160, 0, 200, 0), 1); // the redraw box
            g.DrawRectangle(pen, Rectangle.Round(pose.Box));
            g.DrawLine(Pens.Red, c.X - 12, c.Y, c.X + 12, c.Y); // the cursor
            g.DrawLine(Pens.Red, c.X, c.Y - 12, c.X, c.Y + 12);
        }
        var ink = surface.Ink;
        ink.Color = style.Ink;
        ink.Begin(new PointF(w * 0.1f, h * 0.85f), ArmGeometry.InkWidth(o._sizeBase));
        for (int i = 1; i <= 40; i++)
        {
            float t = i / 40f;
            ink.Extend(new PointF(w * (0.1f + 0.3f * t), h * (0.85f - 0.25f * MathF.Sin(t * MathF.PI))), arrow: true);
        }
        ink.Draw(g, new RectangleF(0, 0, w, h));

        using var output = new Bitmap(w, h);
        using (var og = Graphics.FromImage(output))
        {
            og.Clear(Color.FromArgb(236, 238, 242));
            og.DrawImage(surface.Bitmap, 0, 0);
        }
        output.Save(path, ImageFormat.Png);
    }

    /// Times the per-frame work (pose + draw) for a cursor sweeping across a w×h screen.
    public static string Bench(PointerStyle style, int w, int h, int frames)
    {
        using var o = Offscreen(style);
        using var surface = Surface.Offscreen(w, h);
        o.UseAsMainMonitor(surface.Size);
        double grip = w / 2.0;
        var lastBox = RectangleF.Empty;
        var times = new List<double>();
        for (int i = 0; i < frames; i++)
        {
            float t = i / (float)frames;
            var c = new PointF(w * (0.1f + 0.8f * t), h * (0.3f + 0.3f * MathF.Sin(t * 12)));
            grip += (ArmGeometry.GripTargetX(c.X, w) - grip) * 0.1;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var pose = o.ComputePose(c, (float)grip, surface.Size, 0);
            var dirty = RectangleF.Union(lastBox, pose.Box);
            lastBox = pose.Box;
            o._painter.Render(surface, dirty, pose, o._asset, Look);
            times.Add(System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        }
        times.Sort();
        var steady = times.Take(times.Count - 1).ToList(); // drop the first-frame image scaling outlier
        return FormattableString.Invariant(
            $"{style.Id} {w}x{h}: median {steady[steady.Count / 2]:0.00} ms, p95 {steady[(int)(steady.Count * 0.95)]:0.00} ms, max {times[^1]:0.00} ms");
    }
#endif
}
