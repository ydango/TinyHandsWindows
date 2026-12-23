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
    private const string Instructions = "Click the tray icon or press Ctrl+Alt+H to turn the pointer on.";
    private const string EscTaken = "Another app is using Esc: click ✕ to exit";
    private const int HotToggle = 1, HotClear = 2, HotEsc = 3;

    private readonly Toolbar _toolbar;
    private readonly Overlay _overlay;
    private readonly ContextMenuStrip _menu = new();
    private readonly TrayIcon _icon;
    private readonly Hotkeys _hotkeys;
    private readonly Watchdog _watchdog;
    private readonly HashSet<object> _openMenus = [];
    private SettingsWindow? _settingsWindow;
    private bool _clickThrough;

    public TrayApp()
    {
        _toolbar = new Toolbar(); // the first Control: it installs the WinForms SynchronizationContext
        _toolbar.CreateControl();
        _ = _toolbar.Handle;
        _overlay = new Overlay(SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext());

        _overlay.ActiveChanged += OnActiveChanged;
        _overlay.MonitorChanged += (_, workArea) =>
        {
            _toolbar.PlaceOn(workArea);
            PublishOwnWindows();
        };
        _overlay.ClickThroughChanged += on =>
        {
            _clickThrough = on;
            _toolbar.SetClickThrough(on);
            WriteState();
        };
        _overlay.StyleChanged += style =>
        {
            _toolbar.SetSelected(style);
            _toolbar.SetSoundOn(SoundOn);
            WriteState();
        };

        _toolbar.Pick += Pick;
        _toolbar.TogglePen += TogglePen;
        _toolbar.ToggleSound += () => SetSound(!SoundOn);
        _toolbar.ExitPointer += ExitPointer;
        _toolbar.PickInk += PickInk;
        _toolbar.MenuOpenChanged += open => SetMenuOpen(_toolbar, open);
        LetClicksReach(_toolbar);
        _toolbar.SetSelected(_overlay.Style);
        _toolbar.SetSoundOn(SoundOn);

        _menu.Opening += (_, _) => { TrayMenu.Fill(_menu, this); SetMenuOpen(_menu, true); };
        _menu.Closed += (_, _) => SetMenuOpen(_menu, false);
        _icon = new TrayIcon(_menu, Toggle);
        _overlay.FailsafeTripped += () => _icon.Notify("TinyHands turned the pointer off",
            "Something went wrong, so your mouse and cursor were given back. Turn it on again when you like.",
            ToolTipIcon.Warning);

        _hotkeys = new Hotkeys(OnHotkey);
        bool toggleWorks = _hotkeys.Register(HotToggle, HOT_KEY_MODIFIERS.MOD_CONTROL | HOT_KEY_MODIFIERS.MOD_ALT, VIRTUAL_KEY.VK_H);
        bool clearWorks = _hotkeys.Register(HotClear, HOT_KEY_MODIFIERS.MOD_CONTROL | HOT_KEY_MODIFIERS.MOD_ALT, VIRTUAL_KEY.VK_X);
        if (!toggleWorks) Log.Write("Ctrl+Alt+H is taken by another app");
        if (!clearWorks) Log.Write("Ctrl+Alt+X is taken by another app");

        Settings.Changed += OnSettingsChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.PowerModeChanged += OnPowerMode;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _overlay.Start();
        _watchdog = new Watchdog(() => _overlay.IsActive, () => _overlay.HeartbeatAge, reason => _overlay.Failsafe($"watchdog: {reason}"));
        WriteState();

        if (!Settings.Current.HintShown)
        {
            _icon.Notify("TinyHands is in the tray", Instructions, ms: 6000);
        }
        if (TakenShortcuts.News(!toggleWorks, !clearWorks) is { } news)
        {
            _icon.Notify("Another app is using a TinyHands shortcut", news, ToolTipIcon.Warning);
        }
        foreach (var s in Settings.Current.PinnedPointers()) Thumbnails.Request(s.Id); // warm up the toolbar
    }

    /// For BeginInvoke from other threads.
    public Control Invoker => _toolbar;

    /// For the end-to-end tests, which use the real app.
    internal Overlay Overlay => _overlay;
    internal Toolbar Toolbar => _toolbar;
    internal SettingsWindow? SettingsWindow => _settingsWindow;

    public bool IsOn => _overlay.IsActive;
    public PointerStyle Style => _overlay.Style;
    public bool SoundOn => Settings.Current.SoundFor(Style);

    public void Toggle() => _overlay.Toggle();
    public void ClearDrawing() => _overlay.Clear();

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

    public void SetSound(bool on)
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

    public void OpenSettings()
    {
        if (_settingsWindow == null)
        {
            var window = _settingsWindow = new SettingsWindow(Pick) { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath), TopMost = IsOn };
            window.ListOpenChanged += open => SetMenuOpen(window, open);
            window.FormClosed += (_, _) =>
            {
                _settingsWindow = null;
                SetMenuOpen(window, false);
                PublishOwnWindows();
            };
            LetClicksReach(window);
            window.Show();
        }
        if (_settingsWindow.WindowState == FormWindowState.Minimized) _settingsWindow.WindowState = FormWindowState.Normal;
        _settingsWindow.Activate();
    }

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
                _icon.Notify("TinyHands is already running", Instructions, ms: 3000);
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
        _settingsWindow?.Close();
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
        if (_settingsWindow != null) _settingsWindow.TopMost = on; // clicks there go through, so nothing else may cover it
        if (on)
        {
            bool escWorks = _hotkeys.Register(HotEsc, 0, VIRTUAL_KEY.VK_ESCAPE); // Esc is only ours while the pointer is on
            if (!escWorks) Log.Write("Esc is taken by another app");
            ShowToolbar(Settings.Current.ShowToolbar);
            if (!Settings.Current.HintShown)
            {
                Settings.Update(s => s.HintShown = true);
                _toolbar.ShowHint("Click to tap · Drag to draw · Ctrl for an arrow · Shift for the highlighter · Alt+click to click for real · " + (escWorks ? "Esc to exit" : EscTaken), 10000);
            }
            else if (!escWorks)
            {
                _toolbar.ShowHint(EscTaken, 5000);
            }
            if (!escWorks && !Settings.Current.ShowToolbar)
            {
                _icon.Notify("Another app is using Esc", "Click the tray icon to turn the pointer off.", ToolTipIcon.Warning);
            }
        }
        else
        {
            _hotkeys.Unregister(HotEsc);
            ShowToolbar(false);
            _clickThrough = false;
        }
        WriteState();
    }

    private void OnHotkey(int id)
    {
        switch (id)
        {
            case HotToggle: Toggle(); break;
            case HotClear: ClearDrawing(); break;
            case HotEsc: ExitPointer(); break;
        }
    }

    private void OnSettingsChanged()
    {
        _overlay.SettingsChanged();
        _toolbar.SetSoundOn(SoundOn);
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
        var windows = new List<Rectangle>();
        if (_toolbar.Visible) windows.Add(_toolbar.Bounds);
        if (_settingsWindow is { Visible: true, WindowState: FormWindowState.Normal } settings) windows.Add(settings.Bounds);
        _overlay.SetOwnWindows([.. windows]);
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
    }
}
