using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using static TinyHand.Native;

namespace TinyHand;

/// One see-through window covering one monitor, and the bitmap it shows.
///
/// The window is layered (per-pixel alpha), transparent to clicks, topmost, a tool window (no
/// taskbar button, ignored by Alt+Tab and FancyZones) and never activated. Its pixels live in a
/// DIB section that GDI+ draws into directly; <see cref="Present"/> hands the changed part to
/// the compositor.
internal sealed class Surface : IDisposable
{
    public const string WindowClass = "TinyHandOverlay";
    private static bool s_presentFailed;

    public Rectangle Rect { get; private init; }
    public IntPtr Hwnd { get; private set; }
    public Bitmap Bitmap { get; private init; } = null!;
    public Graphics G { get; private init; } = null!;
    public Ink Ink { get; } = new();
    public bool Shown { get; set; }

    private IntPtr _memDc, _dib, _oldBitmap;

    public Size Size => Rect.Size;

    /// A surface with no window, for tests and the developer checks.
    public static Surface Offscreen(int w, int h)
    {
        var bitmap = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        return new Surface { Rect = new Rectangle(0, 0, w, h), Bitmap = bitmap, G = Graphics.FromImage(bitmap) };
    }

    public static Surface Create(Rectangle rect, IntPtr instance)
    {
        var hwnd = CreateWindowEx(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
            WindowClass, "TinyHand", WS_POPUP, rect.X, rect.Y, rect.Width, rect.Height, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        if (hwnd == IntPtr.Zero)
        {
            Log.Write($"overlay window failed: {Marshal.GetLastWin32Error()}");
        }
        var screen = GetDC(IntPtr.Zero);
        var memDc = CreateCompatibleDC(screen);
        ReleaseDC(IntPtr.Zero, screen);
        var bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = rect.Width,
            biHeight = -rect.Height, // negative: rows run top to bottom, like a GDI+ bitmap
            biPlanes = 1,
            biBitCount = 32,
        };
        var dib = CreateDIBSection(memDc, ref bmi, 0, out var bits, IntPtr.Zero, 0);
        var old = SelectObject(memDc, dib);
        // GDI+ draws straight into the DIB's memory, so presenting needs no copy.
        var bitmap = new Bitmap(rect.Width, rect.Height, rect.Width * 4, PixelFormat.Format32bppPArgb, bits);
        var g = Graphics.FromImage(bitmap);
        g.Clear(Color.Transparent);
        return new Surface { Rect = rect, Hwnd = hwnd, Bitmap = bitmap, G = g, _memDc = memDc, _dib = dib, _oldBitmap = old };
    }

    public PointF ToLocal(Point screen) => new(screen.X - Rect.X, screen.Y - Rect.Y);

    public InputEvent ToLocal(InputEvent e) => e with { X = e.X - Rect.X, Y = e.Y - Rect.Y };

    /// Shows the part of the bitmap inside `dirty` on screen. Only that part is sent to the
    /// compositor, which is what keeps a 4K overlay cheap.
    public unsafe void Present(Rectangle dirty)
    {
        if (Hwnd == IntPtr.Zero)
        {
            return;
        }
        var dst = new POINT(Rect.X, Rect.Y);
        var size = new SIZE(Rect.Width, Rect.Height);
        var src = new POINT(0, 0);
        var blend = new BLENDFUNCTION { BlendOp = AC_SRC_OVER, SourceConstantAlpha = 255, AlphaFormat = AC_SRC_ALPHA };
        var rc = new RECT(dirty.Left, dirty.Top, dirty.Right, dirty.Bottom);
        var info = new UPDATELAYEREDWINDOWINFO
        {
            cbSize = (uint)sizeof(UPDATELAYEREDWINDOWINFO),
            pptDst = &dst,
            psize = &size,
            hdcSrc = _memDc,
            pptSrc = &src,
            pblend = &blend,
            dwFlags = ULW_ALPHA,
            prcDirty = &rc,
        };
        if (!UpdateLayeredWindowIndirect(Hwnd, ref info) && !s_presentFailed)
        {
            s_presentFailed = true; // log once, not every frame
            Log.Write($"UpdateLayeredWindowIndirect failed: {Marshal.GetLastWin32Error()}");
        }
    }

    public void Dispose()
    {
        if (Hwnd != IntPtr.Zero) DestroyWindow(Hwnd);
        G.Dispose();
        Bitmap.Dispose();
        if (_memDc != IntPtr.Zero)
        {
            SelectObject(_memDc, _oldBitmap);
            DeleteObject(_dib);
            DeleteDC(_memDc);
        }
        Hwnd = _memDc = _dib = IntPtr.Zero;
    }
}

/// The overlay windows: one per monitor that has the pointer or some ink on it. A monitor gets a
/// window when the pointer first reaches it, and loses it once the pointer has left and its ink
/// has faded. Used only on the render thread.
internal sealed class MonitorSurfaces
{
    private readonly List<Surface> _all = new();
    private WndProc? _wndProc; // kept alive: Windows calls it for every overlay window
    private IntPtr _instance;

    public IReadOnlyList<Surface> All => _all;

    /// The surface on the monitor under the pointer.
    public Surface? Current { get; private set; }

    /// Registers the overlay window class. Call once, on the thread that will own the windows.
    public void RegisterWindowClass()
    {
        _wndProc = (h, m, w, l) => DefWindowProc(h, m, w, l);
        var wc = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = GetModuleHandle(null),
            lpszClassName = Surface.WindowClass,
        };
        RegisterClassEx(ref wc);
        _instance = wc.hInstance;
    }

    /// Makes the surface for `monitor` current, creating and showing its window if needed. The
    /// old current surface is dropped if it has no ink left.
    public Surface SwitchTo(Rectangle monitor)
    {
        if (Current is { } old && old.Ink.Count == 0)
        {
            Remove(old);
        }
        var next = _all.FirstOrDefault(s => s.Rect == monitor);
        if (next == null)
        {
            next = Surface.Create(monitor, _instance);
            _all.Add(next);
        }
        Current = next;
        if (!next.Shown)
        {
            next.Present(new Rectangle(Point.Empty, monitor.Size)); // fill the window before it appears
            ShowWindow(next.Hwnd, SW_SHOWNOACTIVATE);
            next.Shown = true;
        }
        BringToTop(next);
        return next;
    }

    /// Lets go of a surface that is not current (its ink has faded or been cleared).
    public void Drop(Surface s)
    {
        if (s != Current)
        {
            Remove(s);
        }
    }

    public void DropAll()
    {
        foreach (var s in _all) s.Dispose();
        _all.Clear();
        Current = null;
    }

    /// Monitors were added, removed, moved or resized: lets go of windows that no longer match one.
    /// If the current one goes, the next frame puts the pointer on the right monitor again.
    public void DropStale(IReadOnlyCollection<Rectangle> monitors)
    {
        foreach (var s in _all.ToArray())
        {
            if (!monitors.Contains(s.Rect))
            {
                Remove(s);
            }
        }
    }

    /// Other topmost windows (a video call's floating panel, say) can end up above ours; this
    /// puts every overlay window back on top. Called about once a second.
    public void KeepOnTop()
    {
        foreach (var s in _all) BringToTop(s);
    }

    /// For tests and developer checks: uses a surface that has no window.
    internal void UseOffscreen(Surface s)
    {
        _all.Add(s);
        Current = s;
    }

    private void Remove(Surface s)
    {
        _all.Remove(s);
        s.Dispose();
        if (s == Current)
        {
            Current = null;
        }
    }

    private static void BringToTop(Surface s) =>
        SetWindowPos(s.Hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

    /// The monitor nearest to a screen point: its full area and its work area (minus the taskbar).
    public static bool TryGetMonitor(Point p, out Rectangle bounds, out Rectangle workArea)
    {
        var mon = MonitorFromPoint(new POINT(p.X, p.Y), MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(mon, ref mi))
        {
            bounds = workArea = Rectangle.Empty;
            return false;
        }
        bounds = mi.rcMonitor.ToRectangle();
        workArea = mi.rcWork.ToRectangle();
        return true;
    }

    public static List<Rectangle> MonitorRects()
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
}
