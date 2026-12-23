using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TinyHands;

/// "TinyHands view": a live copy of another app's window with the hand and the ink on top, to share in a video call.
///
/// Why: when someone shares a single window, Windows captures only that window, without anything drawn over it, so the
/// hand is missing. This window can be shared instead. Windows itself keeps both copies up to date (they are DWM
/// thumbnails, like the previews on the taskbar), so nothing here draws or reads any pixels.
///
/// It stays exactly behind the real window, where the user doesn't see it. It can't be hidden or minimized, because
/// then nothing could capture it.
internal sealed class SharedView : Form
{
    public const string Title = "TinyHands view";
    private const int FollowEveryMs = 30;

    private readonly Func<IReadOnlyList<OverlayWindow>> _overlay;
    private readonly System.Windows.Forms.Timer _follow = new() { Interval = FollowEveryMs };
    private readonly Stack<OpenWindow> _earlier = new();
    private readonly List<(nint Copy, Rectangle Bounds)> _overlayCopies = [];
    private nint _targetCopy;
    private Rectangle _frame, _window; // where the real window is, without and with its invisible edge

    /// The window it shows was closed, and so was this one.
    public event Action? TargetClosed;

    /// `overlay` tells where the overlay's windows are.
    public SharedView(OpenWindow target, Func<IReadOnlyList<OverlayWindow>> overlay)
    {
        _overlay = overlay;
        Target = target;
        Text = Title;
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Black;
        _follow.Tick += (_, _) => Follow();
    }

    /// The window it shows now.
    public OpenWindow Target { get; private set; }

    /// Shows another window instead. The call goes on sharing this one, so nobody has to share again.
    public void SwitchTo(OpenWindow target)
    {
        if (target.Hwnd == Target.Hwnd) return;
        _earlier.Push(Target);
        CopyTarget(target);
    }

    /// The overlay opened or closed a window.
    public void OverlayChanged()
    {
        foreach (var (copy, _) in _overlayCopies) _ = PInvoke.DwmUnregisterThumbnail(copy);
        _overlayCopies.Clear();
        foreach (var window in _overlay())
        {
            if (Copy(window.Hwnd) is { } copy) _overlayCopies.Add((copy, window.Bounds));
        }
        PlaceCopies();
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        CopyTarget(Target);
        _follow.Start();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e) => e.Cancel = true; // it is always as big as the real window

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == PInvoke.WM_ACTIVATE && (m.WParam & 0xFFFF) != 0) // chosen on the taskbar or with Alt+Tab
        {
            BeginInvoke(() => BringToFront(Target));
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _follow.Dispose();
        base.Dispose(disposing); // the copies go with the window
    }

    /// Shows a window to the user, also when it is minimized.
    public static void BringToFront(OpenWindow window)
    {
        if (PInvoke.IsIconic(window.Hwnd)) PInvoke.ShowWindow(window.Hwnd, SHOW_WINDOW_CMD.SW_RESTORE);
        PInvoke.SetForegroundWindow(window.Hwnd);
    }

    private void CopyTarget(OpenWindow target)
    {
        Target = target;
        if (_targetCopy != 0) _ = PInvoke.DwmUnregisterThumbnail(_targetCopy);
        _targetCopy = Copy(target.Hwnd) ?? 0;
        _frame = Rectangle.Empty;
        Follow();
        OverlayChanged(); // later copies are drawn over earlier ones, so the hand has to come after the window
    }

    private nint? Copy(HWND window) => PInvoke.DwmRegisterThumbnail((HWND)Handle, window, out nint copy).Succeeded ? copy : null;

    /// Keeps up with the real window as it moves, changes size, is minimized or closes.
    internal void Follow()
    {
        if (!PInvoke.IsWindow(Target.Hwnd))
        {
            GoBack();
            return;
        }
        if (PInvoke.IsIconic((HWND)Handle)) PInvoke.ShowWindow((HWND)Handle, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE); // "Show desktop" minimizes everything

        bool shown = PInvoke.IsWindowVisible(Target.Hwnd) && !PInvoke.IsIconic(Target.Hwnd);
        // With the real window out of the way, this one would be in plain sight, so it waits next to the screens.
        var frame = shown ? FrameOf(Target.Hwnd) : new Rectangle(new Point(SystemInformation.VirtualScreen.Right + 100, 0), Size);
        PInvoke.GetWindowRect(Target.Hwnd, out var window);
        if (frame != _frame || window != _window) // a new theme or border style can change the edge alone
        {
            (_frame, _window) = (frame, window);
            PInvoke.SetWindowPos((HWND)Handle, Target.Hwnd, frame.X, frame.Y, frame.Width, frame.Height, SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
            MatchCorners();
            if (shown) PlaceCopies();
        }
        StayBehind();
    }

    /// The window was closed: shows the one from before it, as after a slide show, or closes.
    private void GoBack()
    {
        while (_earlier.TryPop(out var earlier))
        {
            if (PInvoke.IsWindow(earlier.Hwnd))
            {
                CopyTarget(earlier);
                return;
            }
        }
        _follow.Stop();
        Close();
        TargetClosed?.Invoke();
    }

    private void StayBehind()
    {
        if (NextVisible(Target.Hwnd) == Handle) return;
        PInvoke.SetWindowPos((HWND)Handle, Target.Hwnd, 0, 0, 0, 0,
            SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
    }

    private static HWND NextVisible(HWND window)
    {
        do
        {
            window = PInvoke.GetWindow(window, GET_WINDOW_CMD.GW_HWNDNEXT);
        }
        while (!window.IsNull && !PInvoke.IsWindowVisible(window));
        return window;
    }

    /// Round corners behind round corners, or this window's would stick out.
    private unsafe void MatchCorners()
    {
        var style = (WINDOW_STYLE)PInvoke.GetWindowLong(Target.Hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE);
        bool round = style.HasFlag(WINDOW_STYLE.WS_THICKFRAME) && !PInvoke.IsZoomed(Target.Hwnd);
        var corners = round ? DWM_WINDOW_CORNER_PREFERENCE.DWMWCP_ROUND : DWM_WINDOW_CORNER_PREFERENCE.DWMWCP_DONOTROUND;
        PInvoke.DwmSetWindowAttribute((HWND)Handle, DWMWINDOWATTRIBUTE.DWMWA_WINDOW_CORNER_PREFERENCE, &corners, sizeof(DWM_WINDOW_CORNER_PREFERENCE));
    }

    private void PlaceCopies()
    {
        if (_targetCopy != 0 && PInvoke.DwmQueryThumbnailSourceSize(_targetCopy, out var picture).Succeeded)
        {
            Place(_targetCopy, PartInFrame(_window, _frame, picture), new Rectangle(Point.Empty, _frame.Size), visible: true);
        }
        foreach (var (copy, bounds) in _overlayCopies)
        {
            var part = Rectangle.Intersect(bounds, _frame);
            Place(copy, Offset(part, bounds.Location), Offset(part, _frame.Location), visible: !part.IsEmpty);
        }
    }

    private static void Place(nint copy, Rectangle from, Rectangle to, bool visible)
    {
        var properties = new DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = PInvoke.DWM_TNP_RECTSOURCE | PInvoke.DWM_TNP_RECTDESTINATION | PInvoke.DWM_TNP_VISIBLE,
            rcSource = from,
            rcDestination = to,
            fVisible = visible,
        };
        _ = PInvoke.DwmUpdateThumbnailProperties(copy, properties);
    }

    private static Rectangle Offset(Rectangle area, Point origin) => new(area.X - origin.X, area.Y - origin.Y, area.Width, area.Height);

    /// The part of a window's picture that the user sees. Windows adds an invisible edge around most windows, for resizing
    /// them; how wide it is depends on the window's style, the theme and the display scaling. It leaves that out of the picture's size, but still measures from the edge's corner. The picture is smaller
    /// than the window when Windows enlarges an old app to suit the display scaling.
    internal static Rectangle PartInFrame(Rectangle window, Rectangle frame, Size picture)
    {
        double scale = (double)picture.Width / Math.Max(1, frame.Width);
        return new Rectangle((int)Math.Round((frame.X - window.X) * scale), (int)Math.Round((frame.Y - window.Y) * scale), picture.Width, picture.Height);
    }

    /// Where the user sees a window, without its invisible edge.
    internal static unsafe Rectangle FrameOf(HWND window)
    {
        RECT frame;
        if (PInvoke.DwmGetWindowAttribute(window, DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS, &frame, (uint)sizeof(RECT)).Succeeded) return frame;
        PInvoke.GetWindowRect(window, out frame);
        return frame;
    }
}
