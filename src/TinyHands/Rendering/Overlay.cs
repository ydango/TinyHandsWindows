using System.Diagnostics;
using Windows.Win32;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace TinyHands;

/// The pointer on screen. Coordinates the pieces that draw it:
/// <list type="bullet">
/// <item><see cref="RenderThread"/> runs everything below on one thread that owns the windows.</item>
/// <item><see cref="MonitorSurfaces"/> keeps one see-through window per monitor that needs one.</item>
/// <item><see cref="PointerController"/> turns input into press, hold, grip movement and ink.</item>
/// <item><see cref="PassThroughAreas"/> knows where clicks always go through.</item>
/// <item><see cref="ArmGeometry"/> works out the pose; <see cref="PointerPainter"/> draws it.</item>
/// </list>
/// Public methods are safe to call from any thread: they post work to the render thread.
/// Everything marked "render thread" below must only be touched there.
internal sealed partial class Overlay : IFrameSource, IDisposable
{
    private readonly SynchronizationContext _ui;
    private readonly RenderThread _thread;
    private volatile bool _failsafe;
    private volatile PointerStyle _publicStyle;
    private volatile OverlayWindow[] _windows = [];

    // ---- render thread ----
    private readonly MonitorSurfaces _monitors = new();
    private readonly PointerController _pointer = new();
    private readonly PointerPainter _painter = new();
    private readonly FrameTimes _frameTimes = new();
    private readonly PassThroughAreas _passThrough;
    private List<(Rectangle Monitor, Ink Lines)> _cleared = []; // what undo brings back
    private bool _active;
    private PointerStyle _style;
    private HandAsset? _asset;
    private float _sizeBase; // what sizes are measured against on the current monitor
    private Func<Point>? _cursorOverride; // tests drive a simulated cursor

    // What is on screen now, so a frame redraws only what changed.
    private string _lastPoseKey = "";
    private RectangleF _lastPoseBox;
    private RectangleF _pendingDirty;
    private bool _handAsMouse; // as in the settings when they were last applied
    private bool _systemCursorShown; // over the toolbar or taskbar the normal cursor replaces the hand

    private long _lastFrame;
    private long _lastMove;
    private Point _lastCursor = new(int.MinValue, int.MinValue);
    private long _lastChores;
    private long _lastPopupCheck;

    public Overlay(SynchronizationContext ui)
    {
        _ui = ui;
        _thread = new RenderThread(this);
        Input = new InputHook(_thread.Wake);
        _passThrough = new PassThroughAreas(areas => Input.PassThrough = areas);
        _monitors.Changed += () =>
        {
            _windows = [.. _monitors.All.Select(s => new OverlayWindow(s.Hwnd, s.Rect))];
            Raise(() => WindowsChanged?.Invoke());
        };
        _style = Settings.Current.ChosenPointer();
        _publicStyle = _style;
    }

    // ---- events, raised on the UI thread ----
    public event Action<bool>? ActiveChanged;
    public event Action<Rectangle, Rectangle>? MonitorChanged;
    public event Action<bool>? ClickThroughChanged;
    public event Action<PointerStyle>? StyleChanged;
    public event Action? FailsafeTripped;
    public event Action? WindowsChanged;

    public InputHook Input { get; }
    public volatile bool IsActive;
    public PointerStyle Style => _publicStyle;

    /// The windows the hand and the ink are drawn in, one for each monitor in use. Empty while the pointer is off.
    public IReadOnlyList<OverlayWindow> Windows => _windows;

    /// How long ago the render thread last went round its loop.
    public long HeartbeatAge => _thread.HeartbeatAge;

    public void Start()
    {
        Input.Start();
        _thread.Start();
    }

    /// Stops everything and gives the mouse and cursor back. Raises no events from here on, even
    /// ones already on their way to the UI thread, which is about to tear down what they'd touch.
    public void Shutdown()
    {
        _shutDown = true;
        _thread.Stop(2000);
        Input.Stop();
        CursorHider.Show();
    }

    public void Post(Action action) => _thread.Post(action);
    public void Activate() => Post(DoActivate);
    public void Deactivate() => Post(DoDeactivate);
    public void Toggle() => Post(() => { if (_active) DoDeactivate(); else DoActivate(); });
    public void Clear() => Post(DoClear);
    public void Undo() => Post(DoUndo);
    public void DisplayChanged() => Post(DropStaleSurfaces);
    public void SetStyle(PointerStyle style) => Post(() => DoSetStyle(style));

    public void SettingsChanged() => Post(() =>
    {
        bool wasMouse = _handAsMouse;
        ApplyInputSettings();
        _lastPoseKey = "";
        // Without the double tap there is no way back, so clicks then do what the settings say.
        if (_active && (_handAsMouse != wasMouse || !Settings.Current.DoubleShiftClickThrough) && Input.ClickThrough != _handAsMouse)
        {
            Input.ClickThrough = _handAsMouse;
            ClickThroughWasSwitched(_handAsMouse);
        }
    });

    /// Where TinyHands' own windows (the toolbar, the settings window) are, so clicks there reach them.
    public void SetOwnWindows(Rectangle[] windows) => Post(() => _passThrough.SetOwnWindows(windows));

    /// Called by the watchdog, on its own thread, when the render or UI thread stops responding
    /// while the pointer is on, and after an unexpected error on the UI thread. Gives the mouse and the
    /// cursor back at once, without waiting for a stuck thread; the render thread finishes turning off when it recovers.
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
        Log.Write($"{reason}; released the mouse and restored the cursor");
        _thread.Wake.Set();
        Raise(() => { ActiveChanged?.Invoke(false); FailsafeTripped?.Invoke(); });
    }

    private volatile bool _shutDown;

    private void Raise(Action a) => _ui.Post(_ =>
    {
        if (!_shutDown) a();
    }, null);

    [Conditional("DEBUG")]
    private void AssertRenderThread() =>
        Debug.Assert(!_thread.IsStarted || _thread.IsCurrent, "overlay state used off the render thread");

    // ======================= render thread =======================

    void IFrameSource.Started() => _monitors.RegisterWindowClass();

    void IFrameSource.BeforeWork()
    {
        if (_failsafe)
        {
            // Failsafe already released the mouse, perhaps while this thread was stuck; finish turning off.
            _failsafe = false;
            DoDeactivate();
        }
    }

    bool IFrameSource.WantsFrames => _active && !_failsafe;

    bool IFrameSource.Frame() => Frame();

    void IFrameSource.Stopping()
    {
        DoDeactivate();
        Dispose();
    }

    /// Releases the pictures. The render thread does this as it ends; to stop the overlay, call <see cref="Shutdown"/>.
    public void Dispose()
    {
        _painter.Dispose();
        _asset?.Dispose();
    }

    private void DoActivate()
    {
        AssertRenderThread();
        if (_active)
        {
            return;
        }
        _active = true;
        IsActive = true;
        _pointer.Reset();
        _lastPoseKey = "";
        _lastPoseBox = RectangleF.Empty;
        _lastMove = _lastFrame = Environment.TickCount64;
        if (_asset == null && !_style.IsLaser)
        {
            DoSetStyle(_style);
        }
        ApplyInputSettings();
        Input.SetActive(true, clickThrough: _handAsMouse);
        _systemCursorShown = false;
        CursorHider.Hide();
        try
        {
            Frame();
        }
        catch
        {
            DoDeactivate(); // or clicks would be blocked with nothing on the screen
            throw;
        }
        Log.Write("pointer on");
        Raise(() => ActiveChanged?.Invoke(true));
    }

    private void ApplyInputSettings()
    {
        _handAsMouse = Settings.Current.HandAsMouse;
        Input.AltClicks = Settings.Current.AltClicksThrough;
        Input.AltDraws = Settings.Current.AltDraws();
        Input.DoubleShift = Settings.Current.DoubleShiftClickThrough;
    }

    private void DoDeactivate()
    {
        AssertRenderThread();
        if (!_active)
        {
            return;
        }
        _active = false;
        IsActive = false;
        Input.SetActive(false);
        CursorHider.Show();
        SoundOutput.KeepAwake(false);
        _pointer.Reset();
        _monitors.DropAll();
        _cleared = [];
        if (_frameTimes.TakeSummary() is { } summary)
        {
            Log.Write(summary);
        }
        Log.Write("pointer off");
        Raise(() => ActiveChanged?.Invoke(false));
    }

    /// Switches pointer. A hand whose picture can't be loaded falls back to the laser dot.
    private void DoSetStyle(PointerStyle style)
    {
        AssertRenderThread();
        var next = style.IsLaser ? null : HandAsset.Load(style);
        if (!style.IsLaser && next == null)
        {
            style = PointerStyles.Find(PointerStyles.LaserId)!;
        }
        _asset?.Dispose();
        _asset = next;
        _style = style;
        _publicStyle = style;
        _lastPoseKey = "";
        _pendingDirty.Include(_lastPoseBox);
        _thread.Wake.Set();
        Raise(() => StyleChanged?.Invoke(style));
    }

    private void DoClear()
    {
        AssertRenderThread();
        var withInk = _monitors.All.Where(s => s.Ink.Count > 0).ToList();
        if (withInk.Count == 0)
        {
            return; // clearing twice doesn't lose what the first time cleared
        }
        _cleared = [.. withInk.Select(s => (s.Rect, s.Ink.Copy()))];
        foreach (var s in withInk)
        {
            var area = s.Ink.Clear();
            if (s == _monitors.Current) _pendingDirty.Include(area);
            else _monitors.Drop(s);
        }
    }

    /// Takes away the newest line on any monitor. With no lines left, brings back the ones that were last cleared.
    private void DoUndo()
    {
        AssertRenderThread();
        if (!_active)
        {
            return;
        }
        if (_monitors.All.MaxBy(s => s.Ink.Newest) is { Ink.Count: > 0 } newest)
        {
            Repaint(newest, newest.Ink.RemoveNewest()); // the next frame lets go of the window if that was its last line
            return;
        }
        var monitors = MonitorSurfaces.MonitorRects();
        foreach (var (monitor, lines) in _cleared.Where(c => monitors.Contains(c.Monitor))) // it may have been unplugged since
        {
            var surface = _monitors.Open(monitor);
            Repaint(surface, surface.Ink.BringBack(lines, Environment.TickCount64));
        }
        _cleared = [];
    }

    /// Redraws an area where the ink has changed: with the pointer in the next frame, or at once on the other monitors.
    private void Repaint(Surface surface, RectangleF area)
    {
        if (surface == _monitors.Current) _pendingDirty.Include(area);
        else _painter.RenderInk(surface, area);
    }

    private void DropStaleSurfaces()
    {
        var monitors = MonitorSurfaces.MonitorRects();
        _monitors.DropStale(monitors);
        Log.Write($"display settings changed: {monitors.Count} monitor(s), {_monitors.All.Count} overlay window(s) kept");
    }

    /// Draws one frame. Returns true while something is moving, so the next frame follows at
    /// the display's refresh rate.
    private bool Frame()
    {
        AssertRenderThread();
        long now = Environment.TickCount64;
        double dt = Math.Clamp((now - _lastFrame) / 1000.0, 0, 0.1);
        _lastFrame = now;

        PInvoke.GetCursorPos(out var p);
        var cursor = _cursorOverride?.Invoke() ?? new Point(p.X, p.Y);
        FollowToMonitor(cursor, now);
        if (_monitors.Current is not { } surface)
        {
            return false;
        }
        if (cursor != _lastCursor)
        {
            _lastCursor = cursor;
            _lastMove = now;
        }
        DoChores(cursor, now);
        SoundOutput.KeepAwake(SoundOutput.ShouldBeAwake(Settings.Current.SoundFor(_style), mouseStillForMs: now - _lastMove));

        var dirty = _pendingDirty;
        _pendingDirty = RectangleF.Empty;
        dirty.Include(HandleInput(surface, now));
        double fadeSeconds = Settings.Current.FadeSeconds;
        dirty.Include(surface.Ink.Tick(now, fadeSeconds));
        bool otherInkFading = FadeInkOnOtherMonitors(now, fadeSeconds);
        UpdateSystemCursor(cursor);

        var local = surface.ToLocal(cursor);
        bool settling = _pointer.Settle(local.X, surface.Size.Width, dt);
        var pose = _systemCursorShown ? null : ComputePose(local, (float)_pointer.GripX!.Value, surface.Size, _pointer.Press);
        dirty.Include(PoseChange(pose));

        if (!dirty.IsEmpty)
        {
            _frameTimes.Time(() => _painter.Render(surface, dirty, pose, _asset, Look));
        }

        return now - _lastMove < Tuning.StillAfterMs
               || settling
               || _pointer.Held
               || surface.Ink.IsDrawing
               || surface.Ink.IsFading(fadeSeconds)
               || otherInkFading;
    }

    /// When the cursor crosses to another monitor, the pointer and any new ink move with it.
    private void FollowToMonitor(Point cursor, long now)
    {
        if (!MonitorSurfaces.TryGetMonitor(cursor, out var monitor, out var workArea) || _monitors.Current?.Rect == monitor)
        {
            return;
        }
        if (_monitors.Current is { } old)
        {
            // Leaving a monitor: finish any stroke there and take the hand off it. Its ink stays and fades there.
            old.Ink.End(now);
            _pendingDirty.Include(_lastPoseBox);
            _painter.RenderInk(old, _pendingDirty);
        }
        _monitors.SwitchTo(monitor);
        _sizeBase = MonitorSurfaces.SizeBaseAt(cursor);
        _pointer.MonitorChanged();
        _pendingDirty = RectangleF.Empty;
        _lastPoseBox = RectangleF.Empty;
        _lastPoseKey = "";
        Log.Write($"pointer on monitor {monitor} (cursor {cursor}), {_monitors.All.Count} overlay window(s)");
        Raise(() => MonitorChanged?.Invoke(monitor, workArea));
    }

    /// About once a second: keep our windows on top, and notice changed display scaling and taskbars that moved. More often:
    /// notice Search, Start and the like opening or closing.
    private void DoChores(Point cursor, long now)
    {
        if (now - _lastChores > Tuning.ChoresEveryMs)
        {
            _lastChores = now;
            _monitors.KeepOnTop();
            _sizeBase = MonitorSurfaces.SizeBaseAt(cursor);
            _passThrough.FindTaskbars();
        }
        if (now - _lastPopupCheck >= Tuning.PopupCheckMs)
        {
            _lastPopupCheck = now;
            _passThrough.FindPopups();
        }
    }

    private RectangleF HandleInput(Surface surface, long now)
    {
        var dirty = RectangleF.Empty;
        var pen = PenFor(_style, _sizeBase, ctrl: Win32.KeyDown(VIRTUAL_KEY.VK_CONTROL), shift: Win32.KeyDown(VIRTUAL_KEY.VK_SHIFT));
        while (Input.TryDequeue(out var e))
        {
            if (e.Kind == InputKind.ToggleClickThrough)
            {
                ClickThroughWasSwitched(Input.ClickThrough);
                continue;
            }
            if (e.Kind == InputKind.Down && Win32.KeyDown(VIRTUAL_KEY.VK_MENU))
            {
                Win32.KeepAltFromOpeningMenu();
            }
            dirty.Include(_pointer.Handle(surface.ToLocal(e), surface.Ink, pen, now, out bool tapped));
            if (tapped)
            {
                PlayTap();
            }
        }
        if (surface.Ink.IsDrawing)
        {
            dirty.Include(surface.Ink.SetPen(pen)); // Ctrl or Shift pressed or released mid-stroke
        }
        return dirty;
    }

    private void ClickThroughWasSwitched(bool on)
    {
        if (on && _monitors.Current is { } surface)
        {
            _pointer.CancelPress(surface.Ink, Environment.TickCount64);
        }
        Raise(() => ClickThroughChanged?.Invoke(on));
    }

    /// What dragging draws with these settings: Ctrl adds an arrowhead to a line, Shift borrows the other pen.
    internal static InkPen PenFor(PointerStyle style, float sizeBase, bool ctrl, bool shift) =>
        Settings.Current.Highlighter != shift
            ? new InkPen(Tuning.HighlighterColor, ArmGeometry.HighlighterWidth(sizeBase), Arrow: false, Highlighter: true)
            : new InkPen(Settings.Current.ChosenInk().For(style), ArmGeometry.InkWidth(sizeBase, Settings.Current.ChosenThickness().Scale), ctrl);

    /// Ink left on other monitors keeps fading there; a monitor with nothing left lets its window go.
    /// Returns true while any of it is still fading.
    private bool FadeInkOnOtherMonitors(long now, double fadeSeconds)
    {
        bool fading = false;
        foreach (var s in _monitors.All.ToArray())
        {
            if (s == _monitors.Current) continue;
            var changed = s.Ink.Tick(now, fadeSeconds);
            if (!changed.IsEmpty) _painter.RenderInk(s, changed);
            if (s.Ink.Count == 0) _monitors.Drop(s);
            else fading |= s.Ink.IsFading(fadeSeconds);
        }
        return fading;
    }

    /// Over our own windows, the taskbar, a system pop-up or an open menu, show the normal cursor instead
    /// of the hand, since clicks there go through. Not mid-press, so a drag doesn't flicker between the two.
    private void UpdateSystemCursor(Point cursor)
    {
        bool overUi = Input.Suspended || Input.IsOverPassThrough(cursor.X, cursor.Y);
        if (overUi == _systemCursorShown || _pointer.Held)
        {
            return;
        }
        _systemCursorShown = overUi;
        if (overUi) CursorHider.Show(); else CursorHider.Hide();
        _lastPoseKey = "";
    }

    /// The area to redraw because the pointer moved: where it was and where it is now.
    private RectangleF PoseChange(Pose? pose)
    {
        string key = pose?.Key ?? "hidden";
        if (key == _lastPoseKey)
        {
            return RectangleF.Empty;
        }
        _lastPoseKey = key;
        var box = pose?.Box ?? RectangleF.Empty;
        var dirty = _lastPoseBox;
        dirty.Include(box);
        _lastPoseBox = box;
        return dirty;
    }

    private static HandLook Look => new(Settings.Current.ShowShadow, Settings.Current.BambooHandle);

    private Pose ComputePose(PointF cursor, float gripX, Size monitor, double press)
    {
        double size = Settings.Current.PointerSize;
        return _style.IsLaser || _asset == null
            ? ArmGeometry.Laser(cursor, _sizeBase, size, press)
            : ArmGeometry.Hand(_asset.Shape, cursor, gripX, monitor.Height, _sizeBase, size, press, Look.Shadow);
    }

    private void PlayTap()
    {
        if (Settings.Current.SoundFor(_style))
        {
            ThreadPool.QueueUserWorkItem(_ => TapSound.Play()); // off the render thread: never delay a frame
        }
    }
}
