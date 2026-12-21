using System.Collections.Concurrent;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using static TinyHand.Native;

namespace TinyHand;

/// The see-through, click-through window that covers the monitor under the pointer and
/// shows the hand (or laser dot) and the ink. Everything here runs on one render thread
/// that owns the window; other threads talk to it through Post().
internal sealed class Overlay
{
    private readonly SynchronizationContext _ui;
    private readonly AutoResetEvent _wake = new(false);
    private readonly ConcurrentQueue<Action> _commands = new();
    private readonly ImageAttributes _attrs = new();
    private Thread? _thread;
    private WndProc? _wndProc;
    private IntPtr _instance;
    private volatile bool _quit;
    private long _heartbeat = Environment.TickCount64;
    private volatile bool _failsafe;

    // ---- events, raised on the UI thread ----
    public event Action<bool>? ActiveChanged;
    public event Action<Rectangle, Rectangle>? MonitorChanged;
    public event Action<bool>? ClickThroughChanged;
    public event Action<PointerStyle>? StyleChanged;

    public InputHook Input { get; }
    public volatile bool IsActive;
    private volatile PointerStyle _publicStyle;
    public PointerStyle Style => _publicStyle;

    // ---- one see-through window per monitor that has ink or the pointer on it ----
    private sealed class Surface : IDisposable
    {
        public Rectangle Rect;
        public IntPtr Hwnd, MemDc, Dib, OldBitmap;
        public Bitmap Bitmap = null!;
        public Graphics G = null!;
        public readonly Ink Ink = new();
        public bool Shown;

        public static Surface Offscreen(int w, int h)
        {
            var s = new Surface { Rect = new Rectangle(0, 0, w, h), Bitmap = new Bitmap(w, h, PixelFormat.Format32bppPArgb) };
            s.G = Graphics.FromImage(s.Bitmap);
            return s;
        }

        public static Surface Create(Rectangle rect, IntPtr instance)
        {
            var s = new Surface { Rect = rect };
            s.Hwnd = CreateWindowEx(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
                "TinyHandOverlay", "TinyHand", WS_POPUP, rect.X, rect.Y, rect.Width, rect.Height, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
            if (s.Hwnd == IntPtr.Zero)
            {
                Log.Write($"overlay window failed: {Marshal.GetLastWin32Error()}");
            }
            var screen = GetDC(IntPtr.Zero);
            s.MemDc = CreateCompatibleDC(screen);
            ReleaseDC(IntPtr.Zero, screen);
            var bmi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = rect.Width,
                biHeight = -rect.Height, // top-down
                biPlanes = 1,
                biBitCount = 32,
            };
            s.Dib = CreateDIBSection(s.MemDc, ref bmi, 0, out var bits, IntPtr.Zero, 0);
            s.OldBitmap = SelectObject(s.MemDc, s.Dib);
            s.Bitmap = new Bitmap(rect.Width, rect.Height, rect.Width * 4, PixelFormat.Format32bppPArgb, bits);
            s.G = Graphics.FromImage(s.Bitmap);
            s.G.Clear(Color.Transparent);
            return s;
        }

        public void Dispose()
        {
            if (Hwnd != IntPtr.Zero) DestroyWindow(Hwnd);
            G.Dispose();
            Bitmap.Dispose();
            if (MemDc != IntPtr.Zero)
            {
                SelectObject(MemDc, OldBitmap);
                DeleteObject(Dib);
                DeleteDC(MemDc);
            }
            Hwnd = MemDc = Dib = IntPtr.Zero;
        }
    }

    private readonly List<Surface> _surfaces = new();
    private Func<Point>? _cursorOverride; // tests only
    private Surface? _cur;
    private Ink _ink => _cur!.Ink;
    private Bitmap? _surface => _cur?.Bitmap;
    private Rectangle _monitor => _cur?.Rect ?? Rectangle.Empty;

    // ---- render-thread state ----
    private bool _active;
    private PointerStyle _style;
    private HandAsset? _asset;
    private double _press;
    private bool _held;
    private double? _gripX;
    private PointF? _downPoint;
    private RectangleF _lastArmBox;
    private RectangleF _pendingDirty;
    private bool _pointerHidden;
    private string _lastPose = "";
    private long _lastFrame;
    private long _lastMove;
    private long _lastTopmost;
    private long _lastTaskbarScan;
    private Point _lastCursor = new(int.MinValue, int.MinValue);
    private Rectangle[] _taskbars = Array.Empty<Rectangle>();
    private Rectangle _toolbarRect;
    private readonly object _toolbarGate = new();
    private int _renders;
    private double _renderMs, _renderMax;

    public Overlay(SynchronizationContext ui)
    {
        _ui = ui;
        Input = new InputHook(_wake);
        _style = PointerStyles.Saved;
        _publicStyle = _style;
        _attrs.SetWrapMode(WrapMode.TileFlipXY);
    }

    public void Start()
    {
        Input.Start();
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(ready))
        {
            IsBackground = true,
            Name = "TinyHand overlay",
            Priority = ThreadPriority.AboveNormal,
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();
    }

    public void Post(Action action)
    {
        _commands.Enqueue(action);
        _wake.Set();
    }

    public void Activate() => Post(DoActivate);
    public void Deactivate() => Post(DoDeactivate);
    public void Toggle() => Post(() => { if (_active) DoDeactivate(); else DoActivate(); });
    public void Clear() => Post(DoClear);
    public void DisplayChanged() => Post(DropStaleSurfaces);
    public void SetStyle(PointerStyle style) => Post(() => DoSetStyle(style));
    public void SettingsChanged() => Post(() =>
    {
        Input.AltClicks = Settings.Current.AltClicksThrough;
        Input.DoubleShift = Settings.Current.DoubleShiftClickThrough;
        _lastPose = "";
        if (!Settings.Current.DoubleShiftClickThrough && Input.ClickThrough)
        {
            Input.ClickThrough = false;
            Raise(() => ClickThroughChanged?.Invoke(false));
        }
    });

    public void SetToolbarRect(Rectangle rect)
    {
        lock (_toolbarGate) _toolbarRect = rect;
        Post(UpdatePassThrough);
    }

    public void Shutdown()
    {
        _quit = true;
        _wake.Set();
        _thread?.Join(2000);
        Input.Stop();
        CursorHider.Show();
    }

    private void Raise(Action a) => _ui.Post(_ => a(), null);

    /// How long ago the render thread last went round its loop.
    public long HeartbeatAge => Environment.TickCount64 - Volatile.Read(ref _heartbeat);

    /// Called by the watchdog, on its own thread, when the render or UI thread stops responding
    /// while the pointer is on: give the mouse and the cursor back right away, without waiting
    /// for the stuck thread. The render thread finishes turning off when it recovers.
    public void Failsafe(string reason)
    {
        if (!IsActive || _failsafe)
        {
            return;
        }
        _failsafe = true;
        IsActive = false;
        Input.SetActive(false);
        CursorHider.Show();
        Log.Write($"watchdog: {reason}; released the mouse and restored the cursor");
        _wake.Set();
        Raise(() => { ActiveChanged?.Invoke(false); FailsafeTripped?.Invoke(); });
    }

    public event Action? FailsafeTripped;

    // ======================= render thread =======================

    private unsafe void Run(ManualResetEventSlim ready)
    {
        timeBeginPeriod(1);
        CreateWindow();
        ready.Set();
        IntPtr wakeHandle = _wake.SafeWaitHandle.DangerousGetHandle();
        while (!_quit)
        {
            Volatile.Write(ref _heartbeat, Environment.TickCount64);
            if (_failsafe)
            {
                // The watchdog already released the mouse while this thread was stuck; finish turning off.
                _failsafe = false;
                if (_active) DoDeactivate();
            }
            while (PeekMessage(out var msg, IntPtr.Zero, 0, 0, PM_REMOVE))
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
            while (_commands.TryDequeue(out var cmd))
            {
                try { cmd(); }
                catch (Exception e) { Log.Write($"overlay command failed: {e}"); }
            }

            bool busy = false;
            if (_active && !_failsafe)
            {
                try { busy = Frame(); }
                catch (Exception e) { Log.Write($"frame failed: {e}"); }
            }

            if (_quit)
            {
                break;
            }
            if (busy)
            {
                if (DwmFlush() != 0) Thread.Sleep(8); // pace to the display refresh
            }
            else
            {
                MsgWaitForMultipleObjectsEx(1, &wakeHandle, _active ? 100u : 0xFFFFFFFF, QS_ALLINPUT, MWMO_INPUTAVAILABLE);
            }
        }
        if (_active) DoDeactivate();
        timeEndPeriod(1);
    }

    private void CreateWindow()
    {
        _wndProc = (h, m, w, l) => DefWindowProc(h, m, w, l);
        var wc = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = GetModuleHandle(null),
            lpszClassName = "TinyHandOverlay",
        };
        RegisterClassEx(ref wc);
        _instance = wc.hInstance;
    }

    private void DoActivate()
    {
        if (_active)
        {
            return;
        }
        _active = true;
        IsActive = true;
        _gripX = null;
        _press = 0;
        _held = false;
        _downPoint = null;
        _lastPose = "";
        _lastArmBox = RectangleF.Empty;
        _lastMove = Environment.TickCount64;
        _lastFrame = _lastMove;
        if (_asset == null && !_style.IsLaser)
        {
            DoSetStyle(_style);
        }
        Input.AltClicks = Settings.Current.AltClicksThrough;
        Input.DoubleShift = Settings.Current.DoubleShiftClickThrough;
        Input.SetActive(true);
        _pointerHidden = false;
        CursorHider.Hide();
        Frame();
        Log.Write("pointer on");
        Raise(() => ActiveChanged?.Invoke(true));
    }

    private void DoDeactivate()
    {
        if (!_active)
        {
            return;
        }
        _active = false;
        IsActive = false;
        Input.SetActive(false);
        CursorHider.Show();
        _held = false;
        _downPoint = null;
        foreach (var s in _surfaces) s.Dispose();
        _surfaces.Clear();
        _cur = null;
        if (_renders > 0)
        {
            Log.Write(FormattableString.Invariant($"rendered {_renders} frames, avg {_renderMs / _renders:0.00} ms, max {_renderMax:0.00} ms"));
        }
        _renders = 0;
        _renderMs = _renderMax = 0;
        Log.Write("pointer off");
        Raise(() => ActiveChanged?.Invoke(false));
    }

    private void DoSetStyle(PointerStyle style)
    {
        var next = style.IsLaser ? null : HandAsset.Load(style);
        if (!style.IsLaser && next == null)
        {
            style = PointerStyles.Find(PointerStyles.LaserId)!;
        }
        _asset?.Dispose();
        _asset = next;
        _style = style;
        _publicStyle = style;
        _lastPose = "";
        Union(ref _pendingDirty, _lastArmBox);
        _wake.Set();
        Raise(() => StyleChanged?.Invoke(style));
    }

    private static double Ease(double k, double dt) => 1 - Math.Pow(1 - k, dt * 120);

    /// One frame. Returns true while something is moving, so the loop keeps the frame rate up.
    private bool Frame()
    {
        long now = Environment.TickCount64;
        double dt = Math.Clamp((now - _lastFrame) / 1000.0, 0, 0.1);
        _lastFrame = now;

        GetCursorPos(out var p);
        var cursor = _cursorOverride?.Invoke() ?? new Point(p.X, p.Y);
        EnsureMonitor(cursor, now);
        if (_cur == null)
        {
            return false;
        }
        if (cursor != _lastCursor)
        {
            _lastCursor = cursor;
            _lastMove = now;
        }
        if (now - _lastTopmost > 1000)
        {
            _lastTopmost = now;
            foreach (var s in _surfaces)
            {
                SetWindowPos(s.Hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
        }
        if (now - _lastTaskbarScan > 1000)
        {
            _lastTaskbarScan = now;
            ScanTaskbars();
        }

        float W = _cur.Rect.Width, H = _cur.Rect.Height;
        PointF Local(int x, int y) => new(x - _monitor.X, y - _monitor.Y);
        var dirty = _pendingDirty;
        _pendingDirty = RectangleF.Empty;
        bool ctrl = KeyDown(VK_CONTROL);

        while (Input.TryDequeue(out var e))
        {
            switch (e.Kind)
            {
                case InputKind.Down:
                    _press = 1;
                    _held = true;
                    PlayTap();
                    if (e.Left)
                    {
                        _downPoint = Local(e.X, e.Y);
                    }
                    break;
                case InputKind.Drag:
                    if (_downPoint is { } start)
                    {
                        var pt = Local(e.X, e.Y);
                        if (!_ink.IsDrawing)
                        {
                            if (Math.Abs(pt.X - start.X) + Math.Abs(pt.Y - start.Y) < 5)
                            {
                                break;
                            }
                            _ink.Color = _style.Ink;
                            _ink.Begin(start, ArmGeometry.InkWidth(W, H));
                        }
                        Union(ref dirty, _ink.Extend(pt, ctrl));
                    }
                    break;
                case InputKind.Up:
                    _held = false;
                    if (e.Left)
                    {
                        _downPoint = null;
                        _ink.End(now);
                    }
                    break;
                case InputKind.InteractDown:
                    _press = 1;
                    _held = true;
                    break;
                case InputKind.InteractUp:
                    _held = false;
                    break;
                case InputKind.ToggleClickThrough:
                    bool on = Input.ClickThrough;
                    if (on)
                    {
                        _held = false;
                        _downPoint = null;
                        _ink.End(now);
                    }
                    Raise(() => ClickThroughChanged?.Invoke(on));
                    break;
            }
        }
        if (_ink.IsDrawing)
        {
            Union(ref dirty, _ink.SetArrow(ctrl));
        }
        Union(ref dirty, _ink.Tick(now));

        // Ink left on other monitors keeps fading there; a monitor with nothing left lets its window go.
        bool othersFading = false;
        foreach (var s in _surfaces.ToArray())
        {
            if (s == _cur) continue;
            var d = s.Ink.Tick(now);
            if (!d.IsEmpty) RenderOn(s, d, null);
            if (s.Ink.Count == 0) Drop(s);
            else othersFading |= s.Ink.IsFading;
        }

        // Over our toolbar, the taskbar or an open menu, show the normal pointer instead of the hand.
        bool overUi = Input.Suspended || Contains(Input.PassThrough, cursor);
        if (overUi != _pointerHidden && !_held)
        {
            _pointerHidden = overUi;
            if (overUi) CursorHider.Show(); else CursorHider.Hide();
            _lastPose = "";
        }

        var c = Local(cursor.X, cursor.Y);
        double targetX = ArmGeometry.GripTargetX(c.X, W);
        _gripX = _gripX is { } gx ? gx + (targetX - gx) * Ease(0.08, dt) : targetX;
        if (!_held)
        {
            _press += (0 - _press) * Ease(0.18, dt);
            if (_press < 0.001) _press = 0;
        }

        var arm = _pointerHidden ? null : ComputePose(c, (float)_gripX.Value, W, H);
        string poseKey = arm?.Key ?? "hidden";
        if (poseKey != _lastPose)
        {
            _lastPose = poseKey;
            Union(ref dirty, _lastArmBox);
            Union(ref dirty, arm?.Box ?? RectangleF.Empty);
            _lastArmBox = arm?.Box ?? RectangleF.Empty;
        }

        if (!dirty.IsEmpty)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            RenderOn(_cur, dirty, arm);
            double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            _renders++;
            _renderMs += ms;
            _renderMax = Math.Max(_renderMax, ms);
        }

        return now - _lastMove < 500
               || _press > 0.002
               || Math.Abs(targetX - _gripX.Value) > 0.5
               || _held
               || _ink.IsDrawing
               || _ink.IsFading
               || othersFading;
    }

    private void PlayTap()
    {
        bool on = _style.IsLaser ? Settings.Current.LaserSound : Settings.Current.HandSound;
        if (on)
        {
            ThreadPool.QueueUserWorkItem(_ => TapSound.Play());
        }
    }

    // ---- pose ----

    private Pose? ComputePose(PointF cursor, float gripX, float W, float H)
    {
        double size = Settings.Current.PointerSize;
        return _style.IsLaser || _asset == null
            ? ArmGeometry.Laser(cursor, W, H, size, _press)
            : ArmGeometry.Hand(_asset.Shape, cursor, gripX, W, H, size, _press, Settings.Current.ShowShadow);
    }

    // ---- drawing ----

    private void RenderOn(Surface surface, RectangleF dirty, Pose? arm)
    {
        var g = surface.G;
        var full = new Rectangle(0, 0, surface.Bitmap.Width, surface.Bitmap.Height);
        var clip = Rectangle.Intersect(Rectangle.FromLTRB(
            (int)Math.Floor(dirty.Left), (int)Math.Floor(dirty.Top),
            (int)Math.Ceiling(dirty.Right), (int)Math.Ceiling(dirty.Bottom)), full);
        if (clip.Width <= 0 || clip.Height <= 0)
        {
            return;
        }

        g.SetClip(clip);
        g.ResetTransform();
        g.CompositingMode = CompositingMode.SourceCopy;
        g.Clear(Color.Transparent);
        g.CompositingMode = CompositingMode.SourceOver;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        surface.Ink.Draw(g, clip);
        if (arm != null)
        {
            if (arm.Laser) DrawLaser(g, arm);
            else DrawArm(g, arm);
        }
        g.ResetTransform();
        g.ResetClip();
        g.Flush(FlushIntention.Sync);
        Present(surface, clip);
    }

    private void DrawLaser(Graphics g, Pose p)
    {
        float r = p.Radius, glow = r * 3.4f;
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(p.Cursor.X - glow, p.Cursor.Y - glow, glow * 2, glow * 2);
            using var brush = new PathGradientBrush(path)
            {
                CenterColor = Color.FromArgb(150, PointerStyles.Red),
                SurroundColors = new[] { Color.FromArgb(0, PointerStyles.Red) },
            };
            var blend = new Blend
            {
                Factors = new[] { 0f, 0.25f, 0.7f, 1f },
                Positions = new[] { 0f, 0.4f, 0.75f, 1f },
            };
            brush.Blend = blend;
            g.FillPath(brush, path);
        }
        using (var b = new SolidBrush(PointerStyles.Red))
        {
            g.FillEllipse(b, p.Cursor.X - r, p.Cursor.Y - r, r * 2, r * 2);
        }
        float core = r * 0.45f;
        using (var b = new SolidBrush(Color.FromArgb(242, 255, 219, 209)))
        {
            g.FillEllipse(b, p.Cursor.X - core, p.Cursor.Y - core, core * 2, core * 2);
        }
    }

    private void DrawArm(Graphics g, Pose p)
    {
        var a = _asset!;
        double restPts = Settings.Current.PointerSize * Math.Min(_surface!.Width, _surface.Height) / (a.Wrist - a.HandTop);
        var (img, shadow, pad) = a.Display(restPts);
        float dw = img.Width, dh = img.Height;
        float handTop = (float)(a.HandTop * dh), wrist = (float)(a.Wrist * dh), rodEnd = (float)(a.RodEnd * dh);
        float rodX = (float)a.RodX;

        float MapX(float sx) => (sx / dw - rodX) * p.WidthPts;
        // hand: [handTop, wrist] -> [-(rodLen+handPts), -rodLen]; rod: [wrist, rodEnd] -> [-rodLen, 0]
        float MapHandY(float sy) => -(p.RodLen + p.HandPts) + (sy - handTop) / (wrist - handTop) * p.HandPts;
        float MapRodY(float sy) => -p.RodLen + (sy - wrist) / Math.Max(1, rodEnd - wrist) * p.RodLen;

        g.InterpolationMode = InterpolationMode.Bilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        // Draw only the columns that hold the stick or the hand; the rest of the picture is transparent.
        float rodL = Math.Max(0, (float)a.RodMinX * dw - 2), rodR = Math.Min(dw, (float)a.RodMaxX * dw + 2);
        float handL = Math.Max(0, (float)a.HandMinX * dw - 2), handR = Math.Min(dw, (float)a.HandMaxX * dw + 3);

        if (Settings.Current.ShowShadow)
        {
            g.ResetTransform();
            g.TranslateTransform(p.GripX + p.ShadowX, p.GripY + p.ShadowY);
            g.RotateTransform(p.Degrees);
            Portion(g, shadow, pad, handL - pad, handR + pad, handTop - pad, wrist, MapX, MapHandY);
            Portion(g, shadow, pad, rodL - pad, rodR + pad, wrist, rodEnd + pad, MapX, MapRodY);
        }

        g.ResetTransform();
        g.TranslateTransform(p.GripX, p.GripY);
        g.RotateTransform(p.Degrees);
        Portion(g, img, 0, rodL, rodR, wrist, rodEnd, MapX, MapRodY);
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

    // ---- window & surface ----

    private void EnsureMonitor(Point cursor, long now)
    {
        var mon = MonitorFromPoint(new POINT(cursor.X, cursor.Y), MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(mon, ref mi))
        {
            return;
        }
        var rect = mi.rcMonitor.ToRectangle();
        if (_cur != null && _cur.Rect == rect)
        {
            return;
        }

        // Leaving a monitor: finish any stroke there, take the hand off it, keep its ink.
        if (_cur is { } old)
        {
            old.Ink.End(now);
            RenderOn(old, _lastArmBox, null);
            if (old.Ink.Count == 0) Drop(old);
        }
        _pendingDirty = RectangleF.Empty;

        var next = _surfaces.FirstOrDefault(s => s.Rect == rect);
        if (next == null)
        {
            next = Surface.Create(rect, _instance);
            _surfaces.Add(next);
        }
        _cur = next;
        _downPoint = null;
        _gripX = null;
        _lastArmBox = RectangleF.Empty;
        _lastPose = "";
        if (!next.Shown)
        {
            Present(next, new Rectangle(0, 0, rect.Width, rect.Height));
            ShowWindow(next.Hwnd, SW_SHOWNOACTIVATE);
            next.Shown = true;
        }
        SetWindowPos(next.Hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        var work = mi.rcWork.ToRectangle();
        Log.Write($"pointer on monitor {rect} (cursor {cursor}), {_surfaces.Count} overlay window(s)");
        Raise(() => MonitorChanged?.Invoke(rect, work));
    }

    private void Drop(Surface s)
    {
        if (s == _cur) return;
        _surfaces.Remove(s);
        s.Dispose();
    }

    private void DoClear()
    {
        foreach (var s in _surfaces.ToArray())
        {
            var area = s.Ink.Clear();
            if (s == _cur) Union(ref _pendingDirty, area);
            else Drop(s);
        }
    }

    /// Monitors were added, removed, moved or resized: let go of windows that no longer match one.
    private void DropStaleSurfaces()
    {
        var monitors = MonitorRects();
        foreach (var s in _surfaces.ToArray())
        {
            if (monitors.Contains(s.Rect)) continue;
            _surfaces.Remove(s);
            s.Dispose();
            if (s == _cur)
            {
                _cur = null; // the next frame puts the pointer on the right monitor again
            }
        }
        Log.Write($"display settings changed: {monitors.Count} monitor(s), {_surfaces.Count} overlay window(s) kept");
    }

    private static unsafe List<Rectangle> MonitorRects()
    {
        var list = new List<Rectangle>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (mon, _, _, _) =>
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(mon, ref mi)) list.Add(mi.rcMonitor.ToRectangle());
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private unsafe void Present(Surface s, Rectangle dirty)
    {
        if (s.Hwnd == IntPtr.Zero)
        {
            return;
        }
        var dst = new POINT(s.Rect.X, s.Rect.Y);
        var size = new SIZE(s.Rect.Width, s.Rect.Height);
        var src = new POINT(0, 0);
        var blend = new BLENDFUNCTION { BlendOp = AC_SRC_OVER, SourceConstantAlpha = 255, AlphaFormat = AC_SRC_ALPHA };
        var rc = new RECT(dirty.Left, dirty.Top, dirty.Right, dirty.Bottom);
        var info = new UPDATELAYEREDWINDOWINFO
        {
            cbSize = (uint)sizeof(UPDATELAYEREDWINDOWINFO),
            pptDst = &dst,
            psize = &size,
            hdcSrc = s.MemDc,
            pptSrc = &src,
            pblend = &blend,
            dwFlags = ULW_ALPHA,
            prcDirty = &rc,
        };
        if (!UpdateLayeredWindowIndirect(s.Hwnd, ref info) && !_presentFailed)
        {
            _presentFailed = true;
            Log.Write($"UpdateLayeredWindowIndirect failed: {Marshal.GetLastWin32Error()}");
        }
    }

    private bool _presentFailed;

    // ---- pass-through areas ----

    private void ScanTaskbars()
    {
        var list = new List<Rectangle>();
        var main = FindWindow("Shell_TrayWnd", null);
        if (main != IntPtr.Zero && GetWindowRect(main, out var r)) list.Add(r.ToRectangle());
        IntPtr next = IntPtr.Zero;
        while ((next = FindWindowEx(IntPtr.Zero, next, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
        {
            if (GetWindowRect(next, out var r2)) list.Add(r2.ToRectangle());
        }
        if (!list.SequenceEqual(_taskbars))
        {
            _taskbars = list.ToArray();
            UpdatePassThrough();
        }
    }

    private void UpdatePassThrough()
    {
        Rectangle toolbar;
        lock (_toolbarGate) toolbar = _toolbarRect;
        Input.PassThrough = toolbar.IsEmpty ? _taskbars : _taskbars.Append(toolbar).ToArray();
    }

    private static bool Contains(Rectangle[] rects, Point p)
    {
        foreach (var r in rects)
        {
            if (r.Contains(p)) return true;
        }
        return false;
    }

#if DEVTOOLS
    /// Draws poses for a few cursor positions, plus an arrow stroke, into a PNG.
    /// Exercises the same geometry and drawing code as the live overlay, without any window or hooks.
    public static void RenderTest(string path, PointerStyle style, int w, int h)
    {
        var o = new Overlay(new SynchronizationContext());
        using var surface = Surface.Offscreen(w, h);
        o._cur = surface;
        var g0 = surface.G;
        g0.SmoothingMode = SmoothingMode.AntiAlias;
        o.DoSetStyle(style);
        var cursors = new[] { new PointF(w * 0.15f, h * 0.2f), new PointF(w * 0.5f, h * 0.45f), new PointF(w * 0.85f, h * 0.7f) };
        foreach (var c in cursors)
        {
            float grip = (float)Math.Clamp(c.X + 0.30 * w, w * 0.15, w * 1.05);
            var pose = o.ComputePose(c, grip, w, h);
            if (pose == null) continue;
            if (pose.Laser) o.DrawLaser(g0, pose); else o.DrawArm(g0, pose);
            using var pen = new Pen(Color.FromArgb(160, 0, 200, 0), 1);
            g0.ResetTransform();
            g0.DrawRectangle(pen, Rectangle.Round(pose.Box));
            g0.DrawLine(Pens.Red, c.X - 12, c.Y, c.X + 12, c.Y);
            g0.DrawLine(Pens.Red, c.X, c.Y - 12, c.X, c.Y + 12);
        }
        o._ink.Color = style.Ink;
        o._ink.Begin(new PointF(w * 0.1f, h * 0.85f), Math.Max(3, Math.Min(w, h) * 0.0055f));
        for (int i = 1; i <= 40; i++)
        {
            float t = i / 40f;
            o._ink.Extend(new PointF(w * (0.1f + 0.3f * t), h * (0.85f - 0.25f * MathF.Sin(t * MathF.PI))), arrow: true);
        }
        o._ink.Draw(g0, new RectangleF(0, 0, w, h));

        using var output = new Bitmap(w, h);
        using (var g = Graphics.FromImage(output))
        {
            g.Clear(Color.FromArgb(236, 238, 242));
            g.DrawImage(surface.Bitmap, 0, 0);
        }
        output.Save(path, ImageFormat.Png);
    }

    /// Times the per-frame work (pose + draw) for a cursor sweeping across a w×h screen.
    public static string Bench(PointerStyle style, int w, int h, int frames)
    {
        var o = new Overlay(new SynchronizationContext());
        using var surface = Surface.Offscreen(w, h);
        o._cur = surface;
        o.DoSetStyle(style);
        o._gripX = w / 2.0;
        var times = new List<double>();
        for (int i = 0; i < frames; i++)
        {
            float t = i / (float)frames;
            var c = new PointF(w * (0.1f + 0.8f * t), h * (0.3f + 0.3f * MathF.Sin(t * 12)));
            double target = Math.Clamp(c.X + 0.30 * w, w * 0.15, w * 1.05);
            o._gripX += (target - o._gripX!.Value) * 0.1;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var pose = o.ComputePose(c, (float)o._gripX.Value, w, h);
            var dirty = RectangleF.Union(o._lastArmBox, pose!.Box);
            o._lastArmBox = pose.Box;
            o.RenderOn(surface, dirty, pose);
            times.Add(System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        }
        times.Sort();
        var steady = times.Take(times.Count - 1).ToList(); // drop the first-frame image scaling outlier
        return FormattableString.Invariant(
            $"{style.Id} {w}x{h}: median {steady[steady.Count / 2]:0.00} ms, p95 {steady[(int)(steady.Count * 0.95)]:0.00} ms, max {times[^1]:0.00} ms");
    }

#endif

    /// Drives the real per-monitor windows with a simulated cursor (no hooks, no cursor hiding):
    /// draw on one monitor, move to another, check the ink stays, then clear.
    public static List<string> MultiMonitorTest()
    {
        var log = new List<string>();
        var monitors = MonitorRects();
        log.Add($"monitors: {string.Join("  ", monitors)}");
        if (monitors.Count < 2)
        {
            log.Add("need two monitors");
            return log;
        }
        Settings.Current.FadeSeconds = 0; // keep strokes (not saved)
        var o = new Overlay(new SynchronizationContext());
        o.CreateWindow();
        o._style = PointerStyles.Find("lavender") ?? PointerStyles.All[0];
        o._asset = HandAsset.Load(o._style);
        o._active = true;
        Point cursor = default;
        o._cursorOverride = () => cursor;
        void Pump(int ms)
        {
            var until = Environment.TickCount64 + ms;
            while (Environment.TickCount64 < until) { o.Frame(); Thread.Sleep(10); }
        }
        string State() => $"windows={o._surfaces.Count} current={o._cur?.Rect} strokes=[{string.Join(",", o._surfaces.Select(s => s.Ink.Count))}]";

        foreach (var m in monitors)
        {
            cursor = new Point(m.X + m.Width / 2, m.Y + m.Height / 2);
            Pump(60);
            var a = o._asset!;
            float S = Math.Min(m.Width, m.Height);
            log.Add(FormattableString.Invariant($"  hand on {m.Width}x{m.Height}: {Settings.Current.PointerSize * S:0} px (by height it would be {Settings.Current.PointerSize * m.Height:0} px)"));
        }

        var A = monitors[0]; var B = monitors[1];
        cursor = new Point(A.X + A.Width / 3, A.Y + A.Height / 2);
        Pump(60);
        o.Input.Inject(new InputEvent(InputKind.Down, cursor.X, cursor.Y, true));
        for (int i = 1; i <= 20; i++)
        {
            o.Input.Inject(new InputEvent(InputKind.Drag, cursor.X + i * 15, cursor.Y - i * 6, true));
        }
        o.Input.Inject(new InputEvent(InputKind.Up, cursor.X + 300, cursor.Y - 120, true));
        Pump(150);
        log.Add($"drew on A: {State()}");

        cursor = new Point(B.X + B.Width / 2, B.Y + B.Height / 2);
        Pump(300);
        log.Add($"moved to B: {State()}");
        bool kept = o._surfaces.Any(s => s.Rect == A && s.Ink.Count == 1) && o._cur?.Rect == B;
        log.Add(kept ? "PASS ink stayed on A while the pointer is on B" : "FAIL ink on A was lost");

        cursor = new Point(A.X + A.Width / 2, A.Y + A.Height / 2);
        Pump(150);
        log.Add($"back to A: {State()}");

        o.DoClear();
        Pump(100);
        log.Add($"cleared: {State()}");
        log.Add(o._surfaces.Count == 1 && o._surfaces.All(s => s.Ink.Count == 0) ? "PASS clear removed ink everywhere" : "FAIL clear");

        o.DropStaleSurfaces();
        log.Add($"display change with same monitors: {State()}");
        foreach (var s in o._surfaces) s.Dispose();
        o._surfaces.Clear();
        return log;
    }

    /// Renders one frame offscreen, through the same clear/ink/pointer path as the live overlay,
    /// and returns the picture (premultiplied ARGB, transparent where nothing is drawn).
    internal static Bitmap RenderFrame(PointerStyle style, int w, int h, PointF cursor, double press = 0, Action<Ink>? ink = null)
    {
        var o = new Overlay(new SynchronizationContext());
        using var surface = Surface.Offscreen(w, h);
        o._cur = surface;
        var g = surface.G;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        o.DoSetStyle(style);
        o._press = press;
        if (ink != null)
        {
            ink(surface.Ink);
            surface.Ink.Draw(g, new RectangleF(0, 0, w, h));
        }
        var pose = o.ComputePose(cursor, (float)ArmGeometry.GripTargetX(cursor.X, w), w, h);
        if (pose != null)
        {
            if (pose.Laser) o.DrawLaser(g, pose); else o.DrawArm(g, pose);
        }
        g.ResetTransform();
        o._asset?.Dispose();
        return (Bitmap)surface.Bitmap.Clone();
    }

    /// The style actually in use after asking for one (a hand that fails to load falls back to the laser).
    internal static string EffectiveStyle(PointerStyle style)
    {
        var o = new Overlay(new SynchronizationContext());
        o.DoSetStyle(style);
        o._asset?.Dispose();
        return o._style.Id;
    }

    private static void Union(ref RectangleF acc, RectangleF r)
    {
        if (r.IsEmpty) return;
        acc = acc.IsEmpty ? r : RectangleF.Union(acc, r);
    }
}
