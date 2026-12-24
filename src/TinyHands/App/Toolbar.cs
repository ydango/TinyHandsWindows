using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TinyHands;

/// One button on the toolbar: everything about it in one place.
/// <param name="Id">The pointer it picks, or one of the toolbar's own ids.</param>
/// <param name="Tip">What it says when the mouse is over it.</param>
/// <param name="Draw">Draws its picture inside the given square.</param>
internal sealed record ToolbarButton(string Id, Func<string> Tip, Action<Graphics, Rectangle> Draw, Action Click)
{
    /// Whether it is shown as chosen.
    public Func<bool> IsOn { get; init; } = () => false;

    /// Leaves a wider gap before it.
    public bool StartsGroup { get; init; }
}

/// The toolbar's colours. Normally dark, so it stands apart from what is being presented.
internal sealed record ToolbarColors(Color Back, Color Text, Color Reminder)
{
    private static readonly ToolbarColors Dark = new(Color.FromArgb(32, 32, 36), Color.FromArgb(235, 235, 240), Color.FromArgb(255, 196, 120));

    /// With a contrast theme, only the theme's own colours, which the user can tell apart.
    public static ToolbarColors Current => AccessibilitySettings.HasContrastTheme()
        ? new ToolbarColors(SystemColors.Window, SystemColors.WindowText, SystemColors.WindowText)
        : Dark;
}

/// The small bar at the bottom of the screen while the pointer is on: pinned pointers,
/// a "more" menu with every pointer, line or highlighter, the line's colour, undo, sound on/off, sharing the window in front, and exit. It never takes focus.
internal sealed class Toolbar : Form
{
    public event Action<PointerStyle>? Pick;
    public event Action? TogglePen;
    public event Action<InkColor>? PickInk;
    public event Action? Undo;
    public event Action? ToggleSound;
    public event Action<OpenWindow>? Share;
    public event Action? ExitPointer;
    public event Action<bool>? MenuOpenChanged;

    /// The window that the share button shares, and the one being shared now.
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] // not for the Visual Studio designer
    public Func<OpenWindow?> WindowInFront { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<OpenWindow?> SharedWindow { get; set; } = () => null;

    private readonly Dictionary<string, Bitmap> _thumbs = new();
    private readonly ToolbarMenu _menu = new(); // every pointer, or the line colours
    private readonly ToolbarButton[] _tools; // the buttons after the pointers; always the same ones
    private readonly List<(Rectangle Area, ToolbarButton Button)> _buttons = []; // all of them, from left to right
    private PointerStyle? _selected;
    private bool _soundOn = true;
    private bool _clickThrough;
    private ToolbarColors _colors = ToolbarColors.Current;
    private string? _hover; // the button under the mouse
    private string? _hint;
    private readonly System.Windows.Forms.Timer _hintTimer = new();
    private Rectangle _monitorWork;

    internal const string MoreId = "::more", PenId = "::pen", InkId = "::ink", UndoId = "::undo", SoundId = "::sound", ShareId = "::share", ExitId = "::exit";

    public Toolbar()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = _colors.Back;
        DoubleBuffered = true;
        Text = "TinyHands toolbar";
        WindowInFront = () => OpenWindows.InFront((HWND)Handle);
        _tools =
        [
            new(MoreId, () => "All pointers", (g, area) => Glyph(g, "\uE712", area), ShowMore), // More
            new(PenId, () => Settings.Current.Highlighter ? "Highlighter on: click for a solid line" : "Draw with a yellow highlighter",
                (g, area) => Glyph(g, "\uE7E6", area, Settings.Current.Highlighter && !AccessibilitySettings.HasContrastTheme() ? Tuning.HighlighterColor : null), // Highlight
                () => TogglePen?.Invoke()) { StartsGroup = true, IsOn = () => Settings.Current.Highlighter },
            new(InkId, () => $"Line color: {Settings.Current.ChosenInk().Title.ToLowerInvariant()}", DrawInkColor, ShowInkColors),
            new(UndoId, () => "Undo the last line or clear (Ctrl+Alt+Z)", (g, area) => Glyph(g, "\uE7A7", area), () => Undo?.Invoke()), // Undo
            new(SoundId, () => _soundOn ? "Mute tap sound" : "Unmute tap sound",
                (g, area) => Glyph(g, _soundOn ? "\uE767" : "\uE74F", area), () => ToggleSound?.Invoke()), // Volume, Mute
            new(ShareId, ShareTip, (g, area) => Glyph(g, "\uE72D", area), ShareWindowInFront) { StartsGroup = true, IsOn = () => SharedWindow() != null }, // Share
            new(ExitId, () => "Turn the pointer off (Esc)", (g, area) => Glyph(g, "\uE711", area), () => ExitPointer?.Invoke()), // Cancel
        ];
        _menu.Opened += (_, _) => MenuOpenChanged?.Invoke(true);
        _menu.Closed += (_, _) => MenuOpenChanged?.Invoke(false);
        _menu.RenderMode = ToolStripRenderMode.System;
        _tip.Popup += (_, _) => ShowOrHideTooltipFromViewers(onlyIfVisible: false);
        _hintTimer.Tick += (_, _) => { _hintTimer.Stop(); _hint = null; Relayout(); };
        Thumbnails.Ready += (id, bmp) =>
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(() =>
            {
                _thumbs[id] = bmp;
                Invalidate();
            });
        };
    }

    // The toolbar must never take the keyboard focus: the presenter's app (a slideshow, an editor)
    // has to stay active while they click here. So it is shown without activating, refuses
    // activation by mouse (WM_MOUSEACTIVATE below), and is a tool window with no taskbar button.
    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= (int)(WINDOW_EX_STYLE.WS_EX_NOACTIVATE | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_TOPMOST);
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Windows 11 look: rounded corners and a dark frame. Both are ignored on Windows 10.
        unsafe
        {
            var round = DWM_WINDOW_CORNER_PREFERENCE.DWMWCP_ROUND;
            PInvoke.DwmSetWindowAttribute((HWND)Handle, DWMWINDOWATTRIBUTE.DWMWA_WINDOW_CORNER_PREFERENCE, &round, (uint)sizeof(DWM_WINDOW_CORNER_PREFERENCE));
            BOOL dark = true;
            PInvoke.DwmSetWindowAttribute((HWND)Handle, DWMWINDOWATTRIBUTE.DWMWA_USE_IMMERSIVE_DARK_MODE, &dark, (uint)sizeof(BOOL));
        }
    }

    /// Keeps the toolbar, its menus and its tooltips out of screen shares and recordings, if the user chose that. The user still sees them.
    /// Call it when the setting changes; each window also gets it whenever it is about to be shown.
    public void ShowOrHideFromViewers()
    {
        // Never on a hidden window with round corners: Windows then draws an empty one on the screen, and leaves it there.
        if (Visible) ShowOrHideFromViewers((HWND)Handle);
        if (_menu.Visible) ShowOrHideFromViewers((HWND)_menu.Handle);
        ShowOrHideTooltipFromViewers(onlyIfVisible: true);
    }

    /// A menu that viewers don't see either.
    private sealed class ToolbarMenu : ContextMenuStrip
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == PInvoke.WM_SHOWWINDOW && m.WParam != 0) ShowOrHideFromViewers((HWND)m.HWnd);
            base.WndProc(ref m);
        }
    }

    private static void ShowOrHideFromViewers(HWND window)
    {
        PInvoke.SetWindowDisplayAffinity(window, Settings.Current.HideToolbarFromViewers ? WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE : WINDOW_DISPLAY_AFFINITY.WDA_NONE);
    }

    private static void ShowOrHideTooltipFromViewers(bool onlyIfVisible)
    {
        // WinForms doesn't say which window is the tooltip's, so go by its kind. Only the toolbar shows any on this thread.
        PInvoke.EnumThreadWindows(PInvoke.GetCurrentThreadId(), (window, _) =>
        {
            if (Win32.ClassName(window).Contains("tooltips_class32", StringComparison.OrdinalIgnoreCase)
                && (!onlyIfVisible || PInvoke.IsWindowVisible(window))) ShowOrHideFromViewers(window);
            return true;
        }, default);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hintTimer.Dispose(); // or it would still go off, and lay out a toolbar that is gone
            _tip.Dispose();
            _menu.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == PInvoke.WM_MOUSEACTIVATE)
        {
            m.Result = (IntPtr)PInvoke.MA_NOACTIVATE;
            return;
        }
        if (m.Msg == PInvoke.WM_SHOWWINDOW && m.WParam != 0) ShowOrHideFromViewers((HWND)m.HWnd); // it is about to be shown
        base.WndProc(ref m);
    }

    private float Scale_ => DeviceDpi / 96f;

    public void SetSelected(PointerStyle style)
    {
        _selected = style;
        Relayout();
    }

    public void SetSoundOn(bool on)
    {
        _soundOn = on;
        Invalidate();
    }

    /// Whether to remind the user that clicks go through.
    public void SetClickThrough(bool on)
    {
        _clickThrough = on;
        Relayout();
    }

    public void ShowHint(string text, int ms)
    {
        _hint = text;
        _hintTimer.Stop();
        _hintTimer.Interval = ms;
        _hintTimer.Start();
        Relayout();
    }

    /// The pictures may have changed on disk: forgets the thumbnails, so they are made again when needed.
    public void ReloadThumbnails()
    {
        Thumbnails.Forget();
        _thumbs.Clear();
        Relayout();
    }

    public void PlaceOn(Rectangle work)
    {
        _monitorWork = work;
        Relayout();
    }

    /// The text left of the buttons: a passing hint, or a reminder that click-through is on.
    internal string? HintText => _hint ?? (_clickThrough ? Messages.ClicksGoThrough : null);

    private List<PointerStyle> ShownStyles()
    {
        var list = Settings.Current.PinnedPointers().ToList();
        if (_selected != null && !list.Any(s => s.Id == _selected.Id))
        {
            list.Insert(0, _selected);
        }
        return list;
    }

    private ToolbarButton ButtonFor(PointerStyle style) =>
        new(style.Id, () => style.Title, style.IsLaser ? DrawLaser : (g, area) => DrawThumbnail(g, area, style.Id), () => Pick?.Invoke(style))
        { IsOn = () => _selected?.Id == style.Id };

    /// The user switched a contrast theme on or off, or to another one.
    protected override void OnSystemColorsChanged(EventArgs e)
    {
        base.OnSystemColorsChanged(e);
        Relayout();
    }

    /// Places the buttons, and sizes and centres the toolbar to fit them. A hint too long for the screen gets more lines.
    /// Also picks up the user's colours and text size from Windows, which may have changed.
    public void Relayout()
    {
        _colors = ToolbarColors.Current;
        BackColor = _colors.Back;
        float s = Scale_;
        int button = (int)(40 * s), gap = (int)(6 * s), padX = (int)(10 * s), padY = (int)(8 * s), groupGap = (int)(10 * s);
        var shown = ShownStyles().Select(ButtonFor).Concat(_tools).ToList();
        int buttonsW = shown.Count * (button + gap) - gap + shown.Count(b => b.StartsGroup) * groupGap;

        _hintArea = Rectangle.Empty;
        if (HintText is { } hint)
        {
            int roomForText = _monitorWork.IsEmpty ? int.MaxValue : Math.Max((int)(120 * s), _monitorWork.Width - buttonsW - padX * 2 - (int)(56 * s));
            using var g = CreateGraphics();
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit; // as when it is drawn, or a word could wrap that shouldn't
            _hintArea.Size = Size.Ceiling(g.MeasureString(hint, HintFont, roomForText));
        }
        int height = Math.Max(button, _hintArea.Height) + padY * 2;
        _hintArea.Location = new Point(padX, (height - _hintArea.Height) / 2);

        _buttons.Clear();
        int x = padX + (_hintArea.IsEmpty ? 0 : _hintArea.Width + (int)(16 * s));
        foreach (var each in shown)
        {
            if (each.StartsGroup) x += groupGap;
            _buttons.Add((new Rectangle(x, (height - button) / 2, button, button), each));
            x += button + gap;
        }
        int width = x - gap + padX;

        if (!_monitorWork.IsEmpty)
        {
            var bounds = new Rectangle(
                _monitorWork.Left + (_monitorWork.Width - width) / 2,
                _monitorWork.Bottom - height - (int)(20 * s),
                width, height);
            if (Bounds != bounds)
            {
                Bounds = bounds;
            }
        }
        Invalidate();
    }

    private Rectangle _hintArea;
    private Font? _hintFont;

    /// In pixels, for this monitor's display scaling and the user's text size.
    private Font HintFont
    {
        get
        {
            float size = 12f * Scale_ * AccessibilitySettings.TextSize();
            return _hintFont?.Size == size ? _hintFont : _hintFont = new Font("Segoe UI", size, GraphicsUnit.Pixel);
        }
    }

    private Font? _iconFont;
    private Font IconFont => _iconFont ??= new Font(Fonts.Icons, 17f * Scale_, GraphicsUnit.Pixel);

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        _iconFont = null;
        Relayout();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        float s = Scale_;

        if (HintText is { } text)
        {
            using var brush = new SolidBrush(_hint != null ? _colors.Text : _colors.Reminder);
            g.DrawString(text, HintFont, brush, _hintArea);
        }

        foreach (var (area, button) in _buttons)
        {
            bool on = button.IsOn();
            if (on || _hover == button.Id) DrawState(g, area, on);
            button.Draw(g, area);
        }
        if (AccessibilitySettings.HasContrastTheme())
        {
            using var edge = new Pen(_colors.Text, 2 * s); // the theme's background may be the same as what is behind the toolbar
            g.DrawRectangle(edge, s, s, Width - 2 * s, Height - 2 * s);
        }
    }

    /// Shows that a button is chosen, or that the mouse is over it.
    private void DrawState(Graphics g, Rectangle button, bool chosen)
    {
        float s = Scale_;
        if (AccessibilitySettings.HasContrastTheme())
        {
            using var outline = Shapes.RoundedRect(button, 9 * s);
            using var pen = new Pen(SystemColors.Highlight, (chosen ? 4 : 1.5f) * s);
            g.DrawPath(pen, outline);
            return;
        }
        using var shape = Shapes.RoundedRect(button, 9 * s);
        using var fill = new SolidBrush(Color.FromArgb(chosen ? 70 : 34, 255, 255, 255));
        g.FillPath(fill, shape);
    }

    // ---- the buttons' pictures ----

    /// The part of a button that its picture fills.
    private Rectangle Inside(Rectangle button) => Rectangle.Inflate(button, -(int)(4 * Scale_), -(int)(4 * Scale_));

    private void DrawInkColor(Graphics g, Rectangle button)
    {
        var inner = Inside(button);
        Shapes.DrawSwatch(g, RectangleF.Inflate(inner, -inner.Width * 0.18f, -inner.Height * 0.18f), LineColor);
    }

    private void DrawLaser(Graphics g, Rectangle button)
    {
        var inner = Inside(button);
        float r = inner.Width * 0.18f;
        var c = new PointF(inner.X + inner.Width / 2f, inner.Y + inner.Height / 2f);
        using var glow = new SolidBrush(Color.FromArgb(70, PointerStyles.Red));
        g.FillEllipse(glow, c.X - r * 2, c.Y - r * 2, r * 4, r * 4);
        using var dot = new SolidBrush(PointerStyles.Red);
        g.FillEllipse(dot, c.X - r, c.Y - r, r * 2, r * 2);
    }

    private void DrawThumbnail(Graphics g, Rectangle button, string id)
    {
        var inner = Inside(button);
        if (_thumbs.TryGetValue(id, out var thumb))
        {
            g.DrawImage(thumb, inner);
            return;
        }
        using var placeholder = new SolidBrush(Color.FromArgb(40, _colors.Text));
        g.FillEllipse(placeholder, Rectangle.Inflate(inner, -inner.Width / 5, -inner.Height / 5));
        Thumbnails.Request(id);
    }

    private void Glyph(Graphics g, string glyph, Rectangle rect, Color? color = null)
    {
        using var brush = new SolidBrush(color ?? _colors.Text);
        using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(glyph, IconFont, brush, rect, fmt);
    }

    /// For the tests: the buttons, where one is on screen, and the menu a button opened.
    internal IReadOnlyList<(Rectangle Area, ToolbarButton Button)> Buttons => _buttons;
    internal Rectangle ButtonOnScreen(string id) => RectangleToScreen(AreaOf(id));
    internal ContextMenuStrip OpenMenu => _menu;

    private Rectangle AreaOf(string id) => _buttons.First(b => b.Button.Id == id).Area;

    internal ToolbarButton? ButtonAt(Point p) => _buttons.FirstOrDefault(b => b.Area.Contains(p)).Button;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var button = ButtonAt(e.Location);
        if (button?.Id == _hover)
        {
            return;
        }
        _hover = button?.Id;
        Invalidate();
        if (button != null)
        {
            _tip.Show(button.Tip(), this, AreaOf(button.Id).Left, -(int)(34 * Scale_), 1500);
        }
        else
        {
            _tip.Hide(this);
        }
    }

    private readonly ToolTip _tip = new();

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = null;
        _tip.Hide(this);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            ButtonAt(e.Location)?.Click();
        }
    }

    /// Names the window, so the user sees what the others would see.
    private string ShareTip()
    {
        if (WindowInFront() is not { } window) return "Share one window with the hand on it";
        string title = OpenWindows.Shorten(window.Title);
        return SharedWindow()?.Hwnd == window.Hwnd ? $"Sharing “{title}”" : $"Share “{title}” with the hand on it";
    }

    private void ShareWindowInFront()
    {
        if (WindowInFront() is { } window) Share?.Invoke(window);
        else ShowHint(Messages.NothingToShare.Text, Messages.NothingToShare.Ms);
    }

    private void ShowMore()
    {
        _menu.Items.Clear();
        foreach (var st in PointerStyles.All)
        {
            var item = new ToolStripMenuItem(st.Title) { Checked = _selected?.Id == st.Id, Tag = st };
            if (_thumbs.TryGetValue(st.Id, out var t)) item.Image = t;
            else Thumbnails.Request(st.Id);
            item.Click += (_, _) => Pick?.Invoke(st);
            _menu.Items.Add(item);
        }
        ShowMenuAbove(MoreId);
    }

    private void ShowInkColors()
    {
        _menu.Items.Clear();
        foreach (var color in InkColors.All)
        {
            var item = new ToolStripMenuItem(color.Title, Shapes.Swatch(color.For(_selected ?? Settings.Current.ChosenPointer())), (_, _) => PickInk?.Invoke(color));
            if (color == Settings.Current.ChosenInk())
            {
                item.Checked = true;
                item.Font = new Font(_menu.Font, FontStyle.Bold); // this menu's look shows no tick next to a picture
            }
            _menu.Items.Add(item);
        }
        ShowMenuAbove(InkId);
    }

    private void ShowMenuAbove(string button)
    {
        var anchor = AreaOf(button);
        _menu.Show(this, new Point(anchor.Left, anchor.Top), ToolStripDropDownDirection.AboveRight);
    }

    private Color LineColor => Settings.Current.ChosenInk().For(_selected ?? Settings.Current.ChosenPointer());
}
