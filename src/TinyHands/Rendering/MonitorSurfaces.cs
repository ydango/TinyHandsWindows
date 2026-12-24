using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.HiDpi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TinyHands;

/// One see-through window covering one monitor, and the bitmap it shows.
///
/// The window is layered (per-pixel alpha), transparent to clicks, topmost, a tool window (no
/// taskbar button, ignored by Alt+Tab and FancyZones) and never activated. Its pixels live in a
/// DIB section that GDI+ draws into directly; <see cref="Present"/> hands the changed part to
/// the compositor.
internal sealed class Surface : IDisposable
{
    public const string WindowClass = "TinyHandsOverlay";
    private static bool _presentFailed;

    public Rectangle Rect { get; private init; }
    public HWND Hwnd { get; private set; }
    public Bitmap Bitmap { get; private init; } = null!;
    public Graphics G { get; private init; } = null!;
    public Ink Ink { get; } = new();

    private HDC _memDc;
    private HBITMAP _dib;
    private HGDIOBJ _oldBitmap;

    public Size Size => Rect.Size;

    /// A surface with no window, for tests and the developer checks.
    public static Surface Offscreen(int w, int h)
    {
        var bitmap = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        return new Surface { Rect = new Rectangle(0, 0, w, h), Bitmap = bitmap, G = Graphics.FromImage(bitmap) };
    }

    public static unsafe Surface Create(Rectangle rect, HINSTANCE instance)
    {
        var hwnd = PInvoke.CreateWindowEx(
            WINDOW_EX_STYLE.WS_EX_LAYERED | WINDOW_EX_STYLE.WS_EX_TRANSPARENT | WINDOW_EX_STYLE.WS_EX_TOPMOST
                | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE,
            WindowClass, "TinyHands", WINDOW_STYLE.WS_POPUP, rect.X, rect.Y, rect.Width, rect.Height,
            default, default, instance, null);
        if (hwnd.IsNull)
        {
            Log.Write($"overlay window failed: {Marshal.GetLastWin32Error()}");
        }
        var screen = PInvoke.GetDC(default);
        var memDc = PInvoke.CreateCompatibleDC(screen);
        _ = PInvoke.ReleaseDC(default, screen);
        var bmi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(BITMAPINFOHEADER),
                biWidth = rect.Width,
                biHeight = -rect.Height, // negative: rows run top to bottom, like a GDI+ bitmap
                biPlanes = 1,
                biBitCount = 32,
            },
        };
        var dib = PInvoke.CreateDIBSection(memDc, &bmi, DIB_USAGE.DIB_RGB_COLORS, out void* bits, default, 0);
        var old = PInvoke.SelectObject(memDc, dib);
        // GDI+ draws straight into the DIB's memory, so presenting needs no copy.
        var bitmap = new Bitmap(rect.Width, rect.Height, rect.Width * 4, PixelFormat.Format32bppPArgb, (IntPtr)bits);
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
        if (Hwnd.IsNull)
        {
            return;
        }
        var dst = Rect.Location;
        var size = new SIZE(Rect.Width, Rect.Height);
        var src = Point.Empty;
        var blend = new BLENDFUNCTION { BlendOp = (byte)PInvoke.AC_SRC_OVER, SourceConstantAlpha = 255, AlphaFormat = (byte)PInvoke.AC_SRC_ALPHA };
        var rc = new RECT(dirty);
        var info = new UPDATELAYEREDWINDOWINFO
        {
            cbSize = (uint)sizeof(UPDATELAYEREDWINDOWINFO),
            pptDst = &dst,
            psize = &size,
            hdcSrc = _memDc,
            pptSrc = &src,
            pblend = &blend,
            dwFlags = UPDATE_LAYERED_WINDOW_FLAGS.ULW_ALPHA,
            prcDirty = &rc,
        };
        if (!PInvoke.UpdateLayeredWindowIndirect(Hwnd, &info) && !_presentFailed)
        {
            _presentFailed = true; // log once, not every frame
            Log.Write($"UpdateLayeredWindowIndirect failed: {Marshal.GetLastWin32Error()}");
        }
    }

    public void Dispose()
    {
        if (!Hwnd.IsNull) PInvoke.DestroyWindow(Hwnd);
        G.Dispose();
        Bitmap.Dispose();
        if (!_memDc.IsNull)
        {
            PInvoke.SelectObject(_memDc, _oldBitmap);
            PInvoke.DeleteObject(_dib);
            PInvoke.DeleteDC(_memDc);
        }
        Hwnd = default;
        _memDc = default;
        _dib = default;
    }
}

/// One of the overlay's windows, for code that only needs to know where it is.
internal readonly record struct OverlayWindow(HWND Hwnd, Rectangle Bounds);

/// The overlay windows: one per monitor that has the pointer or some ink on it. A monitor gets a
/// window when the pointer first reaches it, and loses it once the pointer has left and its ink
/// has faded. Used only on the render thread.
internal sealed class MonitorSurfaces
{
    private readonly List<Surface> _all = new();
    private WNDPROC? _wndProc; // kept alive: Windows calls it for every overlay window
    private HINSTANCE _instance;

    public IReadOnlyList<Surface> All => _all;

    /// A window was opened or closed.
    public event Action? Changed;

    /// The surface on the monitor under the pointer.
    public Surface? Current { get; private set; }

    /// Registers the overlay window class. Call once, on the thread that will own the windows.
    public void RegisterWindowClass()
    {
        _wndProc = (h, m, w, l) => PInvoke.DefWindowProc(h, m, w, l);
        _instance = Win32.ThisModule;
        unsafe
        {
            fixed (char* className = Surface.WindowClass)
            {
                var wc = new WNDCLASSEXW
                {
                    cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                    lpfnWndProc = _wndProc,
                    hInstance = _instance,
                    lpszClassName = className,
                };
                PInvoke.RegisterClassEx(wc);
            }
        }
    }

    /// Makes the surface for `monitor` current, creating and showing its window if needed. The
    /// old current surface is dropped if it has no ink left.
    public void SwitchTo(Rectangle monitor)
    {
        if (Current is { } old && old.Ink.Count == 0)
        {
            Remove(old);
        }
        Current = Open(monitor);
        BringToTop(Current);
    }

    /// The surface for `monitor`, creating and showing its window if it has none.
    public Surface Open(Rectangle monitor)
    {
        if (_all.FirstOrDefault(s => s.Rect == monitor) is { } open)
        {
            return open;
        }
        var surface = Surface.Create(monitor, _instance);
        _all.Add(surface);
        surface.Present(new Rectangle(Point.Empty, monitor.Size)); // fill the window before it appears
        PInvoke.ShowWindow(surface.Hwnd, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
        BringToTop(surface);
        Changed?.Invoke();
        return surface;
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
        Changed?.Invoke();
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

    private void Remove(Surface s)
    {
        _all.Remove(s);
        s.Dispose();
        if (s == Current)
        {
            Current = null;
        }
        Changed?.Invoke();
    }

    private static void BringToTop(Surface s) =>
        PInvoke.SetWindowPos(s.Hwnd, HWND.HWND_TOPMOST, 0, 0, 0, 0,
            SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);

    /// The monitor nearest to a screen point: its full area and its work area (minus the taskbar).
    public static bool TryGetMonitor(Point p, out Rectangle bounds, out Rectangle workArea)
    {
        var monitor = PInvoke.MonitorFromPoint(p, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
        if (!TryGetInfo(monitor, out var mi))
        {
            bounds = workArea = Rectangle.Empty;
            return false;
        }
        bounds = mi.rcMonitor;
        workArea = mi.rcWork;
        return true;
    }

    /// The size base (<see cref="ArmGeometry.SizeBase"/>) on the monitor nearest to a screen point.
    public static float SizeBaseAt(Point p)
    {
        var main = PInvoke.MonitorFromPoint(Point.Empty, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTOPRIMARY);
        var size = TryGetInfo(main, out var mi) ? ((Rectangle)mi.rcMonitor).Size : new Size(1920, 1080);
        return ArmGeometry.SizeBase(size, Dpi(main), Dpi(PInvoke.MonitorFromPoint(p, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST)));
    }

    private static uint Dpi(HMONITOR monitor) =>
        OperatingSystem.IsWindowsVersionAtLeast(8, 1) // always true, but the build wants to be told
        && PInvoke.GetDpiForMonitor(monitor, MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI, out uint dpi, out _).Succeeded ? dpi : 96;

    public static List<Rectangle> MonitorRects()
    {
        var list = new List<Rectangle>();
        unsafe
        {
            PInvoke.EnumDisplayMonitors(default, (RECT?)null, (monitor, _, _, _) =>
            {
                if (TryGetInfo(monitor, out var mi)) list.Add(mi.rcMonitor);
                return true;
            }, default);
        }
        return list;
    }

    private static bool TryGetInfo(HMONITOR monitor, out MONITORINFO info)
    {
        info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        return PInvoke.GetMonitorInfo(monitor, ref info);
    }
}
