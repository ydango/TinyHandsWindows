using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Text.Json;
using Microsoft.Win32;
using static TinyHand.Native;

namespace TinyHand;

/// The app's UI thread: tray icon and menu, global hotkeys, the toolbar, and commands
/// that arrive from tinyhand:// links or the command line.
internal sealed class TrayApp : ApplicationContext
{
    private readonly Toolbar _toolbar;
    private readonly Overlay _overlay;
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu = new();
    private readonly HotkeyWindow _hotkeys;
    private IntPtr _iconHandle;
    private readonly System.Windows.Forms.Timer _uiBeat = new() { Interval = 250 };
    private long _uiHeartbeat = Environment.TickCount64;
    private System.Threading.Timer? _watchdog;
    private bool _clickThrough;

    private const int HotToggle = 1, HotClear = 2, HotEsc = 3;

    public TrayApp()
    {
        _toolbar = new Toolbar(); // first Control: installs the WinForms SynchronizationContext
        _toolbar.CreateControl();
        _ = _toolbar.Handle;
        _overlay = new Overlay(SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext());

        _overlay.ActiveChanged += OnActiveChanged;
        _overlay.MonitorChanged += (_, work) =>
        {
            _toolbar.PlaceOn(work);
            PublishToolbarRect();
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
        _toolbar.ToggleSound += () => SetSound(!SoundOn);
        _toolbar.ExitPointer += () => { _overlay.Clear(); _overlay.Deactivate(); };
        _toolbar.MenuOpenChanged += open => _overlay.Input.Suspended = open;
        _toolbar.Move += (_, _) => PublishToolbarRect();
        _toolbar.Resize += (_, _) => PublishToolbarRect();
        _toolbar.VisibleChanged += (_, _) => PublishToolbarRect();
        _toolbar.SetSelected(_overlay.Style);
        _toolbar.SetSoundOn(SoundOn);

        _menu.Opening += (_, _) => { BuildMenu(); _overlay.Input.Suspended = true; };
        _menu.Closed += (_, _) => _overlay.Input.Suspended = false;

        _tray = new NotifyIcon { Text = "TinyHand", ContextMenuStrip = _menu, Visible = true };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) _overlay.Toggle();
        };
        UpdateIcon(false);

        _hotkeys = new HotkeyWindow(OnHotkey);
        if (!_hotkeys.Register(HotToggle, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 'H'))
        {
            Log.Write("Ctrl+Alt+H is taken by another app");
        }
        _hotkeys.Register(HotClear, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 'X');

        Settings.Changed += () =>
        {
            _overlay.SettingsChanged();
            _toolbar.SetSoundOn(SoundOn);
            _toolbar.Relayout();
            if (_overlay.IsActive) ShowToolbar(Settings.Current.ShowToolbar);
        };
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.PowerModeChanged += OnPowerMode;
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General) UpdateIcon(_overlay.IsActive);
        };

        _overlay.Start();
        StartWatchdog();
        WriteState();

        if (!Settings.Current.HintShown)
        {
            _tray.ShowBalloonTip(6000, "TinyHand is in the tray",
                "Click the tray icon or press Ctrl+Alt+H to turn the pointer on.", ToolTipIcon.None);
        }
        // Warm up thumbnails for the toolbar in the background.
        foreach (var s in PointerStyles.Pinned) if (!s.IsLaser) Thumbnails.Request(s.Id);
    }

    // ---- commands (tinyhand:// links, command line) ----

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
#if DEVTOOLS
            case CommandVerb.DebugHangRender: // dev builds only: freeze the render thread to test the watchdog
                _overlay.Post(() => Thread.Sleep(4000));
                break;
            case CommandVerb.DebugHangUi:
                Thread.Sleep(4500);
                break;
#endif
            case CommandVerb.Hello:
                _tray.ShowBalloonTip(3000, "TinyHand is already running",
                    "Click the tray icon or press Ctrl+Alt+H to turn the pointer on.", ToolTipIcon.None);
                break;
        }
    }

    // ---- watchdog ----

    private void StartWatchdog()
    {
        _uiBeat.Tick += (_, _) => Volatile.Write(ref _uiHeartbeat, Environment.TickCount64);
        _uiBeat.Start();
        _overlay.FailsafeTripped += () => _tray.ShowBalloonTip(5000, "TinyHand turned the pointer off",
            "It stopped responding for a moment, so your mouse and cursor were given back. Turn it on again when you like.", ToolTipIcon.Warning);
        _watchdog = new System.Threading.Timer(_ =>
        {
            long ui = Environment.TickCount64 - Volatile.Read(ref _uiHeartbeat);
            if (Watchdog.Check(_overlay.IsActive, _overlay.HeartbeatAge, ui) is { } reason)
            {
                _overlay.Failsafe(reason);
            }
        }, null, 500, 500);
    }

    // ---- state ----

    private bool SoundOn => _overlay.Style.IsLaser ? Settings.Current.LaserSound : Settings.Current.HandSound;

    private void SetSound(bool on)
    {
        bool laser = _overlay.Style.IsLaser;
        Settings.Update(s =>
        {
            if (laser) s.LaserSound = on; else s.HandSound = on;
        });
        _toolbar.SetSoundOn(on);
        WriteState();
    }

    private void Pick(PointerStyle style)
    {
        Settings.Update(s => s.Style = style.Id);
        _overlay.SetStyle(style);
    }

    private void OnActiveChanged(bool on)
    {
        UpdateIcon(on);
        if (on)
        {
            _hotkeys.Register(HotEsc, MOD_NOREPEAT, VK_ESCAPE);
            ShowToolbar(Settings.Current.ShowToolbar);
            if (!Settings.Current.HintShown)
            {
                Settings.Update(s => s.HintShown = true);
                _toolbar.ShowHint("Click to tap · Drag to draw · Ctrl for an arrow · Alt+click to click for real · Esc to exit", 10000);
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

    private void ShowToolbar(bool show)
    {
        if (show)
        {
            _toolbar.Relayout();
            if (!_toolbar.Visible) _toolbar.Show();
            SetWindowPos(_toolbar.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            Log.Write($"toolbar at {_toolbar.Bounds}, visible={_toolbar.Visible}");
        }
        else if (_toolbar.Visible)
        {
            _toolbar.Hide();
        }
        PublishToolbarRect();
    }

    private void PublishToolbarRect() =>
        _overlay.SetToolbarRect(_toolbar.Visible ? _toolbar.Bounds : Rectangle.Empty);

    private void OnHotkey(int id)
    {
        switch (id)
        {
            case HotToggle: _overlay.Toggle(); break;
            case HotClear: _overlay.Clear(); break;
            case HotEsc: _overlay.Clear(); _overlay.Deactivate(); break;
        }
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect
            or SessionSwitchReason.RemoteDisconnect or SessionSwitchReason.SessionLogoff)
        {
            _overlay.Deactivate();
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => _overlay.DisplayChanged();

    private void OnPowerMode(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) _overlay.Deactivate();
    }

    // ---- tray menu ----

    private void BuildMenu()
    {
        _menu.Items.Clear();
        bool on = _overlay.IsActive;
        _menu.Items.Add(new ToolStripMenuItem(on ? "Turn pointer off" : "Turn pointer on", null, (_, _) => _overlay.Toggle())
        { ShortcutKeyDisplayString = "Ctrl+Alt+H", Font = new Font(_menu.Font, FontStyle.Bold) });
        _menu.Items.Add(new ToolStripMenuItem("Clear drawing", null, (_, _) => _overlay.Clear()) { ShortcutKeyDisplayString = "Ctrl+Alt+X" });
        _menu.Items.Add(new ToolStripSeparator());

        var pointer = new ToolStripMenuItem("Pointer");
        foreach (var st in PointerStyles.All)
        {
            var captured = st;
            pointer.DropDownItems.Add(new ToolStripMenuItem(st.Title, null, (_, _) => Pick(captured)) { Checked = _overlay.Style.Id == st.Id });
        }
        pointer.DropDownItems.Add(new ToolStripSeparator());
        pointer.DropDownItems.Add(new ToolStripMenuItem("Pin current pointer to toolbar", null, (_, _) => TogglePin(_overlay.Style))
        { Checked = Settings.Current.Pinned.Contains(_overlay.Style.Id) });
        pointer.DropDownItems.Add(new ToolStripMenuItem("Open custom hands folder…", null, (_, _) => OpenCustomFolder()));
        pointer.DropDownItems.Add(new ToolStripMenuItem("Reload pointers", null, (_, _) => { PointerStyles.Reload(); _toolbar.Relayout(); }));
        _menu.Items.Add(pointer);

        var sound = new ToolStripMenuItem("Tap sound");
        sound.DropDownItems.Add(new ToolStripMenuItem(_overlay.Style.IsLaser ? "Play for the laser dot" : "Play for hands", null,
            (_, _) => SetSound(!SoundOn))
        { Checked = SoundOn });
        sound.DropDownItems.Add(new ToolStripSeparator());
        foreach (var (id, title) in TapSound.Available)
        {
            var captured = id;
            sound.DropDownItems.Add(new ToolStripMenuItem(title, null, (_, _) =>
            {
                Settings.Update(s => s.TapSound = captured);
                TapSound.Play();
            })
            { Checked = Settings.Current.TapSound == id });
        }
        _menu.Items.Add(sound);

        var size = new ToolStripMenuItem("Pointer size");
        foreach (var (title, value) in new[] { ("Small", 0.09), ("Medium", 0.13), ("Large", 0.18), ("Huge", 0.24) })
        {
            size.DropDownItems.Add(new ToolStripMenuItem(title, null, (_, _) => Settings.Update(s => s.PointerSize = value))
            { Checked = Math.Abs(Settings.Current.PointerSize - value) < 0.005 });
        }
        _menu.Items.Add(size);

        var fade = new ToolStripMenuItem("Drawings fade after");
        foreach (var (title, value) in new[] { ("1 second", 1.0), ("3 seconds", 3.0), ("6 seconds", 6.0), ("10 seconds", 10.0), ("Never", 0.0) })
        {
            fade.DropDownItems.Add(new ToolStripMenuItem(title, null, (_, _) => Settings.Update(s => s.FadeSeconds = value))
            { Checked = Math.Abs(Settings.Current.FadeSeconds - value) < 0.01 });
        }
        _menu.Items.Add(fade);

        var options = new ToolStripMenuItem("Options");
        options.DropDownItems.Add(Check("Show shadow", Settings.Current.ShowShadow, v => Settings.Update(s => s.ShowShadow = v)));
        options.DropDownItems.Add(Check("Show toolbar", Settings.Current.ShowToolbar, v => Settings.Update(s => s.ShowToolbar = v)));
        options.DropDownItems.Add(Check("Hold Alt to click for real", Settings.Current.AltClicksThrough, v => Settings.Update(s => s.AltClicksThrough = v)));
        options.DropDownItems.Add(Check("Double-tap Shift to click through", Settings.Current.DoubleShiftClickThrough, v => Settings.Update(s => s.DoubleShiftClickThrough = v)));
        options.DropDownItems.Add(new ToolStripSeparator());
        options.DropDownItems.Add(Check("Start with Windows", Settings.LaunchAtLogin, v => Settings.LaunchAtLogin = v));
        _menu.Items.Add(options);

        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(new ToolStripMenuItem("How to use", null, (_, _) => ShowHelp()));
        _menu.Items.Add(new ToolStripMenuItem("Quit TinyHand", null, (_, _) => Quit()));
    }

    private static ToolStripMenuItem Check(string text, bool value, Action<bool> set) =>
        new(text, null, (_, _) => set(!value)) { Checked = value };

    private void TogglePin(PointerStyle style)
    {
        Settings.Update(s =>
        {
            if (!s.Pinned.Remove(style.Id)) s.Pinned.Add(style.Id);
        });
    }

    private static void OpenCustomFolder()
    {
        Directory.CreateDirectory(PointerStyles.CustomDirectory);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{PointerStyles.CustomDirectory}\"") { UseShellExecute = true });
    }

    private static void ShowHelp()
    {
        MessageBox.Show(
            "Click the tray icon, or press Ctrl+Alt+H, to turn the pointer on or off.\n\n" +
            "Click — tap (nothing underneath gets clicked)\n" +
            "Hold and drag — draw on the screen\n" +
            "Hold Ctrl while drawing — add an arrowhead\n" +
            "Hold Alt while clicking — click for real\n" +
            "Double-tap Shift — let every click through, until you double-tap again\n" +
            "Ctrl+Alt+X — clear the drawing\n" +
            "Esc — clear everything and turn the pointer off\n\n" +
            "Custom hands: drop a PNG of a hand on a stick (fingertip up, transparent background) " +
            "into the custom hands folder and choose Reload pointers.\n\n" +
            "Automation: Start-Process tinyhand://toggle  (also on, off, clear, style/<id>, sound/on|off|toggle)",
            "TinyHand", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    // ---- tray icon ----

    private void UpdateIcon(bool on)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            bool lightTaskbar = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "SystemUsesLightTheme", 0) is int v && v == 1;
            var fg = lightTaskbar ? Color.FromArgb(28, 28, 30) : Color.White;
            if (on)
            {
                using var bg = new SolidBrush(PointerStyles.Purple);
                g.FillEllipse(bg, 1, 1, 30, 30);
                fg = Color.White;
            }
            var family = new InstalledFontCollection().Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
            using var font = new Font(family, on ? 15 : 18, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(fg);
            using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("\uE7C9", font, brush, new RectangleF(0, 1, 32, 32), fmt); // TouchPointer (pointing hand)
        }
        var old = _iconHandle;
        _iconHandle = bmp.GetHicon();
        _tray.Icon = Icon.FromHandle(_iconHandle);
        _tray.Text = on ? "TinyHand — on" : "TinyHand — off";
        if (old != IntPtr.Zero) DestroyIcon(old);
    }

    // ---- automation state file ----

    public static string StatePath => Path.Combine(Settings.Directory, "state.json");

    private void WriteState()
    {
        try
        {
            var state = new
            {
                pid = Environment.ProcessId,
                on = _overlay.IsActive,
                style = _overlay.Style.Id,
                sound = SoundOn,
                clickThrough = _clickThrough,
                styles = PointerStyles.All.Select(s => new
                {
                    id = s.Id,
                    name = s.Title,
                    type = s.Kind switch { StyleKind.Laser => "laser", StyleKind.Custom => "custom", _ => "hand" },
                }),
            };
            Directory.CreateDirectory(Settings.Directory);
            File.WriteAllText(StatePath, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e)
        {
            Log.Write($"could not write state: {e.Message}");
        }
    }

    public void Quit()
    {
        _watchdog?.Dispose();
        _uiBeat.Stop();
        _overlay.Shutdown();
        _hotkeys.DestroyHandle();
        _tray.Visible = false;
        _tray.Dispose();
        _toolbar.Close();
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerMode;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        try { File.Delete(StatePath); } catch { /* best effort */ }
        CursorHider.Restore();
        ExitThread();
    }

    public Control Invoker => _toolbar;

    /// A message-only window that receives WM_HOTKEY.
    private sealed class HotkeyWindow : NativeWindow
    {
        private readonly Action<int> _onHotkey;
        private readonly HashSet<int> _registered = new();

        public HotkeyWindow(Action<int> onHotkey)
        {
            _onHotkey = onHotkey;
            CreateHandle(new CreateParams { Parent = new IntPtr(-3) }); // HWND_MESSAGE
        }

        public bool Register(int id, uint mods, int vk)
        {
            if (_registered.Contains(id)) return true;
            bool ok = RegisterHotKey(Handle, id, mods, (uint)vk);
            if (ok) _registered.Add(id);
            return ok;
        }

        public void Unregister(int id)
        {
            if (_registered.Remove(id)) UnregisterHotKey(Handle, id);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                _onHotkey((int)m.WParam);
                return;
            }
            base.WndProc(ref m);
        }
    }
}
