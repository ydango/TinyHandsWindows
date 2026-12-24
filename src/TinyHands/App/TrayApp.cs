using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TinyHands;

/// The app itself, on the UI thread. Connects the parts: the tray icon and menu, global hotkeys,
/// the toolbar, the overlay that draws the pointer, and commands from tinyhands:// links or the
/// command line. It holds no logic of its own beyond that wiring.
internal sealed class TrayApp : ApplicationContext, ITrayMenuHost
{
    private const int HotToggle = 1, HotClear = 2, HotEsc = 3, HotUndo = 4;

    private readonly Toolbar _toolbar;
    private readonly Overlay _overlay;
    private readonly ContextMenuStrip _menu = new();
    private readonly TrayIcon _icon;
    private readonly Hotkeys _hotkeys;
    private readonly Watchdog _watchdog;
    private readonly HashSet<object> _openMenus = [];
    private readonly List<Form> _windows = []; // the settings and help windows, while they are open
    private SharedView? _sharedView;
    private bool _clickThrough;

    public TrayApp()
    {
        _toolbar = new Toolbar(); // the first Control: it installs the WinForms SynchronizationContext
        _toolbar.CreateControl();
        _ = _toolbar.Handle;
        _overlay = new Overlay(SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext());

        ConnectOverlay();
        ConnectToolbar();
        _menu.Opening += (_, _) => { TrayMenu.Fill(_menu, this); SetMenuOpen(_menu, true); };
        _menu.Closed += (_, _) => SetMenuOpen(_menu, false);
        _icon = new TrayIcon(_menu, Toggle);
        _hotkeys = new Hotkeys(OnHotkey);
        var (toggleWorks, clearWorks, undoWorks) = RegisterShortcuts();
        ConnectSettingsAndSystem();

        _overlay.Start();
        _watchdog = new Watchdog(() => _overlay.IsActive, () => _overlay.HeartbeatAge, reason => _overlay.Failsafe($"watchdog: {reason}"));
        WriteState();

        foreach (var notice in Messages.Started(toggleWorks, clearWorks, undoWorks)) _icon.Notify(notice);
        foreach (var s in Settings.Current.PinnedPointers()) Thumbnails.Request(s.Id); // warm up the toolbar
    }

    private void ConnectOverlay()
    {
        _overlay.ActiveChanged += OnActiveChanged;
        _overlay.MonitorChanged += (_, workArea) =>
        {
            _toolbar.PlaceOn(workArea);
            PublishOwnWindows();
        };
        _overlay.ClickThroughChanged += on =>
        {
            SetClickThrough(on);
            var hint = Messages.ClickThrough(on);
            _toolbar.ShowHint(hint.Text, hint.Ms);
            WriteState();
        };
        _overlay.StyleChanged += style =>
        {
            _toolbar.SetSelected(style);
            _toolbar.SetSoundOn(SoundOn);
            WriteState();
        };
        _overlay.WindowsChanged += () => _sharedView?.OverlayChanged();
        _overlay.FailsafeTripped += () => _icon.Notify(Messages.TurnedOff);
    }

    private void ConnectToolbar()
    {
        _toolbar.Pick += Pick;
        _toolbar.TogglePen += TogglePen;
        _toolbar.Undo += Undo;
        _toolbar.ToggleSound += () => SetSound(!SoundOn);
        _toolbar.ExitPointer += ExitPointer;
        _toolbar.PickInk += PickInk;
        _toolbar.Share += Share;
        _toolbar.SharedWindow = () => SharedWindow;
        _toolbar.MenuOpenChanged += open => SetMenuOpen(_toolbar, open);
        LetClicksReach(_toolbar);
        _toolbar.SetSelected(_overlay.Style);
        _toolbar.SetSoundOn(SoundOn);
    }

    private const HOT_KEY_MODIFIERS CtrlAlt = HOT_KEY_MODIFIERS.MOD_CONTROL | HOT_KEY_MODIFIERS.MOD_ALT;

    /// Takes Ctrl+Alt+H, and finds out whether another app has it or one of the others.
    private (bool Toggle, bool Clear, bool Undo) RegisterShortcuts()
    {
        bool toggleWorks = _hotkeys.Register(HotToggle, CtrlAlt, VIRTUAL_KEY.VK_H);
        if (!toggleWorks) Log.Write("Ctrl+Alt+H is taken by another app");
        var (clearWorks, undoWorks) = RegisterDrawingShortcuts();
        UnregisterDrawingShortcuts();
        return (toggleWorks, clearWorks, undoWorks);
    }

    /// Ctrl+Alt+X and Ctrl+Alt+Z are only ours while the pointer is on. To Windows, AltGr is Ctrl+Alt, and on many keyboards
    /// AltGr with these keys types something (ź and ż in Polish), which nobody could type while we have them.
    private (bool Clear, bool Undo) RegisterDrawingShortcuts()
    {
        bool clearWorks = _hotkeys.Register(HotClear, CtrlAlt, VIRTUAL_KEY.VK_X);
        if (!clearWorks) Log.Write("Ctrl+Alt+X is taken by another app");
        bool undoWorks = _hotkeys.Register(HotUndo, CtrlAlt, VIRTUAL_KEY.VK_Z);
        if (!undoWorks) Log.Write("Ctrl+Alt+Z is taken by another app");
        return (clearWorks, undoWorks);
    }

    private void UnregisterDrawingShortcuts()
    {
        _hotkeys.Unregister(HotClear);
        _hotkeys.Unregister(HotUndo);
    }

    /// <see cref="Quit"/> disconnects these again: they are static, and would keep this object alive.
    private void ConnectSettingsAndSystem()
    {
        Settings.Changed += OnSettingsChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.PowerModeChanged += OnPowerMode;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    /// For BeginInvoke from other threads.
    public Control Invoker => _toolbar;

    /// For the end-to-end tests, which use the real app.
    internal Overlay Overlay => _overlay;
    internal Toolbar Toolbar => _toolbar;
    internal T? OpenWindow<T>() where T : Form => _windows.OfType<T>().FirstOrDefault();

    public bool IsOn => _overlay.IsActive;
    public PointerStyle Style => _overlay.Style;
    private bool SoundOn => Settings.Current.SoundFor(Style);

    public void Toggle() => _overlay.Toggle();
    public void ClearDrawing() => _overlay.Clear();
    public void Undo() => _overlay.Undo();

    private void ExitPointer()
    {
        _overlay.Clear();
        _overlay.Deactivate();
    }

    public void Pick(PointerStyle style)
    {
        Settings.Update(s => s.Style = style.Id);
        _overlay.SetStyle(style);
    }

    private void SetSound(bool on)
    {
        var style = Style;
        Settings.Update(s => s.SetSoundFor(style, on));
    }

    private static void TogglePen() => SetHighlighter(!Settings.Current.Highlighter);

    public static void SetHighlighter(bool on) => Settings.Update(s => s.Highlighter = on);

    /// Choosing a colour means drawing lines with it, so it puts the highlighter away.
    public static void PickInk(InkColor color) => Settings.Update(s =>
    {
        s.InkColor = color.Id;
        s.Highlighter = false;
    });

    /// Puts the highlighter away too, as choosing a colour does.
    public static void PickThickness(LineThickness thickness) => Settings.Update(s =>
    {
        s.LineThickness = thickness.Id;
        s.Highlighter = false;
    });

    public void OpenSettings() => Open(() =>
    {
        var window = new SettingsWindow(Pick);
        window.ListOpenChanged += open => SetMenuOpen(window, open);
        return window;
    });

    public void OpenHelp() => Open(() => new HelpWindow());

    /// Opens one of our windows, or brings it to the front if it is open already. Clicks on it work while the pointer is on.
    private void Open<T>(Func<T> create) where T : Form
    {
        var window = OpenWindow<T>();
        if (window == null)
        {
            window = create();
            window.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            window.TopMost = IsOn;
            _windows.Add(window);
            window.FormClosed += (_, _) =>
            {
                _windows.Remove(window);
                SetMenuOpen(window, false);
                PublishOwnWindows();
            };
            LetClicksReach(window);
            window.Show();
        }
        if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
        window.Activate();
    }

    public OpenWindow? SharedWindow => _sharedView?.Target;
    public IReadOnlyList<OpenWindow> OpenWindows => TinyHands.OpenWindows.List();

    /// Opens a copy of a window to share in a call, with the hand on it, or shows that window in the copy that is open.
    public void Share(OpenWindow window)
    {
        SharedView.BringToFront(window);
        if (_sharedView != null)
        {
            _sharedView.SwitchTo(window);
            if (_toolbar.Visible) ShowHint(Messages.Shows(window));
            return;
        }
        _sharedView = new SharedView(window, () => _overlay.Windows) { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) };
        _sharedView.FormClosed += (_, _) =>
        {
            _sharedView = null;
            _toolbar.Invalidate(); // its share button is no longer lit
            Log.Write("shared view closed");
        };
        _sharedView.TargetClosed += () => _icon.Notify(Messages.SharedWindowClosed);
        _sharedView.Show();
        Log.Write($"shared view opened at {_sharedView.Bounds}"); // not the title: it can be private
        if (_toolbar.Visible) ShowHint(Messages.NowShareHint); // Windows may hold back notifications during a call
        else _icon.Notify(Messages.NowShare);
    }

    private void ShowHint(ToolbarHint hint) => _toolbar.ShowHint(hint.Text, hint.Ms);

    public void StopSharing() => _sharedView?.Close();

    public void ReloadPointers()
    {
        PointerStyles.Reload();
        _toolbar.ReloadThumbnails();
        _overlay.SetStyle(Settings.Current.ChosenPointer()); // reads its picture again, which may have changed
    }

    /// Runs a command from a tinyhands:// link, the command line, or a later launch.
    public void Handle(string raw)
    {
        var cmd = Command.Parse(raw);
        Log.Write($"command: {cmd}");
        switch (cmd.Verb)
        {
            case CommandVerb.On: _overlay.Activate(); break;
            case CommandVerb.Off: _overlay.Deactivate(); break;
            case CommandVerb.Toggle: _overlay.Toggle(); break;
            case CommandVerb.Clear: _overlay.Clear(); break;
            case CommandVerb.Quit: Quit(); break;
            case CommandVerb.Style:
                if (PointerStyles.Find(cmd.Arg!) is { } style)
                {
                    Pick(style);
                    _overlay.Activate();
                }
                break;
            case CommandVerb.Sound:
                SetSound(cmd.Arg switch { "on" => true, "off" => false, _ => !SoundOn });
                break;
            case CommandVerb.Pen:
                SetHighlighter(cmd.Arg switch { "highlighter" => true, "line" => false, _ => !Settings.Current.Highlighter });
                break;
            case CommandVerb.Hello:
                _icon.Notify(Messages.AlreadyRunning);
                break;
            default:
#if DEVTOOLS
                DevTools.RunDebugCommand(cmd.Verb, _overlay);
#endif
                break;
        }
    }

    /// After an unexpected error on this thread. The app may be in a bad state, so don't leave it holding the mouse.
    public void TurnOffAfterError() => _overlay.Failsafe("error on the UI thread");

    public void Quit()
    {
        _watchdog.Dispose();
        _overlay.Shutdown();
        _hotkeys.Dispose();
        _icon.Dispose();
        foreach (var window in _windows.ToArray()) window.Close();
        StopSharing();
        _toolbar.Close();
        Settings.Changed -= OnSettingsChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerMode;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        StateFile.Delete();
        CursorHider.Restore();
        ExitThread();
    }

    private void OnActiveChanged(bool on)
    {
        _icon.Show(on);
        foreach (var window in _windows) window.TopMost = on; // clicks there go through, so nothing else may cover it
        SetClickThrough(on && Settings.Current.HandAsMouse);
        if (on)
        {
            bool escWorks = _hotkeys.Register(HotEsc, 0, VIRTUAL_KEY.VK_ESCAPE); // Esc is only ours while the pointer is on
            if (!escWorks) Log.Write("Esc is taken by another app");
            RegisterDrawingShortcuts();
            ShowToolbar(Settings.Current.ShowToolbar);
            var (hint, notice) = Messages.PointerOn(escWorks);
            if (hint != null) _toolbar.ShowHint(hint.Text, hint.Ms);
            if (notice != null) _icon.Notify(notice);
        }
        else
        {
            _hotkeys.Unregister(HotEsc);
            UnregisterDrawingShortcuts();
            ShowToolbar(false);
        }
        WriteState();
    }

    private void SetClickThrough(bool on)
    {
        _clickThrough = on;
        _toolbar.SetClickThrough(on);
    }

    private void OnHotkey(int id)
    {
        switch (id)
        {
            case HotToggle: Toggle(); break;
            case HotClear: ClearDrawing(); break;
            case HotUndo: Undo(); break;
            case HotEsc: ExitPointer(); break;
        }
    }

    private void OnSettingsChanged()
    {
        _overlay.SettingsChanged();
        _toolbar.SetSoundOn(SoundOn);
        _toolbar.ShowOrHideFromViewers();
        _toolbar.Relayout();
        if (_overlay.IsActive) ShowToolbar(Settings.Current.ShowToolbar);
        WriteState();
    }

    private void ShowToolbar(bool show)
    {
        if (show)
        {
            _toolbar.Relayout();
            if (!_toolbar.Visible) _toolbar.Show();
            PInvoke.SetWindowPos((HWND)_toolbar.Handle, HWND.HWND_TOPMOST, 0, 0, 0, 0,
                SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
            Log.Write($"toolbar at {_toolbar.Bounds}, visible={_toolbar.Visible}");
        }
        else if (_toolbar.Visible)
        {
            _toolbar.Hide();
        }
        PublishOwnWindows();
    }

    /// Keeps clicks on one of our own windows working while the pointer is on, wherever it moves.
    private void LetClicksReach(Form window)
    {
        window.Move += (_, _) => PublishOwnWindows();
        window.Resize += (_, _) => PublishOwnWindows();
        window.VisibleChanged += (_, _) => PublishOwnWindows();
    }

    /// Tells the overlay where our own windows are, so clicks there reach them.
    private void PublishOwnWindows()
    {
        var open = _windows.Prepend(_toolbar).Where(w => w is { Visible: true, WindowState: FormWindowState.Normal });
        _overlay.SetOwnWindows([.. open.Select(w => w.Bounds)]);
    }

    /// While one of our menus or lists is open, every click goes through, so it can be used. Counted per
    /// owner, because opening one closes another, in no particular order.
    private void SetMenuOpen(object owner, bool open)
    {
        if (open) _openMenus.Add(owner); else _openMenus.Remove(owner);
        _overlay.Input.Suspended = _openMenus.Count > 0;
    }

    private void WriteState() => StateFile.Write(_overlay.IsActive, Style, SoundOn, _clickThrough);

    // Turn the pointer off when the PC locks or sleeps, so nobody comes back to a hijacked mouse.
    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect
            or SessionSwitchReason.RemoteDisconnect or SessionSwitchReason.SessionLogoff)
        {
            _overlay.Deactivate();
        }
    }

    private void OnPowerMode(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) _overlay.Deactivate();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => _overlay.DisplayChanged();

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General) _icon.Show(_overlay.IsActive); // light/dark taskbar
        _toolbar.Relayout(); // text size, contrast theme
    }
}
