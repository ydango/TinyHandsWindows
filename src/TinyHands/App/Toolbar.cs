using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TinyHands;

/// The small bar at the bottom of the screen while the pointer is on: pinned pointers,
/// a "more" menu with every pointer, line or highlighter, the line's colour, sound on/off, and exit. It never takes focus.
internal sealed class Toolbar : Form
{
    public event Action<PointerStyle>? Pick;
    public event Action? TogglePen;
    public event Action<InkColor>? PickInk;
    public event Action? ToggleSound;
    public event Action? ExitPointer;
    public event Action<bool>? MenuOpenChanged;

    private readonly Dictionary<string, Bitmap> _thumbs = new();
    private readonly ContextMenuStrip _menu = new(); // every pointer, or the line colours
    private readonly List<(Rectangle rect, string id)> _hits = new();
    private PointerStyle? _selected;
    private bool _soundOn = true;
    private bool _clickThrough;
    private string? _hover;
    private string? _hint;
    private readonly System.Windows.Forms.Timer _hintTimer = new();
    private Rectangle _monitorWork;

    private const string MoreId = "::more";
    internal const string PenId = "::pen";
    internal const string InkId = "::ink";
    private const string SoundId = "::sound";
    private const string ExitId = "::exit";

    public Toolbar()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(32, 32, 36);
        DoubleBuffered = true;
        Text = "TinyHands toolbar";
        _menu.Opened += (_, _) => MenuOpenChanged?.Invoke(true);
        _menu.Closed += (_, _) => MenuOpenChanged?.Invoke(false);
        _menu.RenderMode = ToolStripRenderMode.System;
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

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == PInvoke.WM_MOUSEACTIVATE)
        {
            m.Result = (IntPtr)PInvoke.MA_NOACTIVATE;
            return;
        }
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

    public void SetClickThrough(bool on)
    {
        _clickThrough = on;
        ShowHint(on ? "Clicks go through · double-tap Shift to tap again" : "Taps · double-tap Shift to click through", 1800);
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
    private string? HintText => _hint ?? (_clickThrough ? "Click-through" : null);

    private List<PointerStyle> ShownStyles()
    {
        var list = PointerStyles.Pinned.ToList();
        if (_selected != null && !list.Any(s => s.Id == _selected.Id))
        {
            list.Insert(0, _selected);
        }
        return list;
    }

    public void Relayout()
    {
        float s = Scale_;
        int button = (int)(40 * s), gap = (int)(6 * s), padX = (int)(10 * s), padY = (int)(8 * s);
        var styles = ShownStyles();
        int hintW = 0;
        if (HintText is { } hint)
        {
            using var g = CreateGraphics();
            hintW = (int)Math.Ceiling(g.MeasureString(hint, HintFont).Width) + (int)(16 * s);
        }
        int count = styles.Count + 5; // more, pen, colour, sound, exit
        int width = padX * 2 + count * button + (count - 1) * gap + (int)(10 * s) + hintW;
        int height = padY * 2 + button;

        _hits.Clear();
        int x = padX;
        if (hintW > 0)
        {
            x += hintW;
        }
        foreach (var st in styles)
        {
            _hits.Add((new Rectangle(x, padY, button, button), st.Id));
            x += button + gap;
        }
        _hits.Add((new Rectangle(x, padY, button, button), MoreId));
        x += button + gap + (int)(10 * s);
        _hits.Add((new Rectangle(x, padY, button, button), PenId));
        x += button + gap;
        _hits.Add((new Rectangle(x, padY, button, button), InkId));
        x += button + gap;
        _hits.Add((new Rectangle(x, padY, button, button), SoundId));
        x += button + gap;
        _hits.Add((new Rectangle(x, padY, button, button), ExitId));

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

    private Font? _hintFont;
    private Font HintFont => _hintFont ??= new Font("Segoe UI", 12f * Scale_, GraphicsUnit.Pixel); // pixels at this monitor's DPI
    private Font? _iconFont;
    private Font IconFont => _iconFont ??= new Font(Fonts.Icons, 17f * Scale_, GraphicsUnit.Pixel);

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        _hintFont = null;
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
            var first = _hits.Count > 0 ? _hits[0].rect : new Rectangle(0, 0, 0, Height);
            var area = new RectangleF((int)(10 * s), 0, first.Left - (int)(14 * s), Height);
            using var brush = new SolidBrush(_hint != null ? Color.FromArgb(230, 230, 235) : Color.FromArgb(255, 196, 120));
            using var fmt = new StringFormat { LineAlignment = StringAlignment.Center, Alignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            g.DrawString(text, HintFont, brush, area, fmt);
        }

        foreach (var (rect, id) in _hits)
        {
            bool selected = _selected?.Id == id || (id == PenId && Settings.Current.Highlighter);
            if (selected || _hover == id)
            {
                using var path = Shapes.RoundedRect(rect, 9 * s);
                using var b = new SolidBrush(selected ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(34, 255, 255, 255));
                g.FillPath(b, path);
            }
            var inner = Rectangle.Inflate(rect, -(int)(4 * s), -(int)(4 * s));
            switch (id)
            {
                case MoreId: Glyph(g, "\uE712", rect); break; // More
                case PenId: Glyph(g, "\uE7E6", rect, Settings.Current.Highlighter ? Tuning.HighlighterColor : null); break; // Highlight
                case InkId: Shapes.DrawSwatch(g, RectangleF.Inflate(inner, -inner.Width * 0.18f, -inner.Height * 0.18f), LineColor); break;
                case SoundId: Glyph(g, _soundOn ? "\uE767" : "\uE74F", rect); break; // Volume / Mute
                case ExitId: Glyph(g, "\uE711", rect); break; // Cancel
                case PointerStyles.LaserId:
                    float r = inner.Width * 0.18f;
                    var c = new PointF(inner.X + inner.Width / 2f, inner.Y + inner.Height / 2f);
                    using (var glow = new SolidBrush(Color.FromArgb(70, PointerStyles.Red)))
                        g.FillEllipse(glow, c.X - r * 2, c.Y - r * 2, r * 4, r * 4);
                    using (var dot = new SolidBrush(PointerStyles.Red))
                        g.FillEllipse(dot, c.X - r, c.Y - r, r * 2, r * 2);
                    break;
                default:
                    if (_thumbs.TryGetValue(id, out var thumb))
                    {
                        g.DrawImage(thumb, inner);
                    }
                    else
                    {
                        using (var ph = new SolidBrush(Color.FromArgb(40, 255, 255, 255)))
                            g.FillEllipse(ph, Rectangle.Inflate(inner, -inner.Width / 5, -inner.Height / 5));
                        Thumbnails.Request(id);
                    }
                    break;
            }
        }
    }

    private void Glyph(Graphics g, string glyph, Rectangle rect, Color? color = null)
    {
        using var brush = new SolidBrush(color ?? Color.FromArgb(235, 235, 240));
        using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(glyph, IconFont, brush, rect, fmt);
    }

    /// For the end-to-end tests: where a button is on screen, and the menu a button opened.
    internal Rectangle ButtonOnScreen(string id) => RectangleToScreen(_hits.First(h => h.id == id).rect);
    internal ContextMenuStrip OpenMenu => _menu;

    private string? HitTest(Point p) => _hits.FirstOrDefault(h => h.rect.Contains(p)).id;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var id = HitTest(e.Location);
        if (id != _hover)
        {
            _hover = id;
            Invalidate();
            var tip = id switch
            {
                null => null,
                MoreId => "All pointers",
                PenId => Settings.Current.Highlighter ? "Highlighter on: click for a solid line" : "Draw with a yellow highlighter",
                InkId => $"Line color: {InkColors.Selected.Title.ToLowerInvariant()}",
                SoundId => _soundOn ? "Mute tap sound" : "Unmute tap sound",
                ExitId => "Turn the pointer off (Esc)",
                _ => PointerStyles.Find(id)?.Title,
            };
            if (tip != null)
            {
                var rect = _hits.First(h => h.id == id).rect;
                _tip.Show(tip, this, rect.Left, -(int)(34 * Scale_), 1500);
            }
            else
            {
                _tip.Hide(this);
            }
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
        if (e.Button != MouseButtons.Left)
        {
            return;
        }
        var id = HitTest(e.Location);
        switch (id)
        {
            case null: return;
            case MoreId: ShowMore(); return;
            case PenId: TogglePen?.Invoke(); return;
            case InkId: ShowInkColors(); return;
            case SoundId: ToggleSound?.Invoke(); return;
            case ExitId: ExitPointer?.Invoke(); return;
        }
        if (PointerStyles.Find(id) is { } style)
        {
            Pick?.Invoke(style);
        }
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
            var item = new ToolStripMenuItem(color.Title, Shapes.Swatch(color.For(_selected ?? PointerStyles.Saved)), (_, _) => PickInk?.Invoke(color));
            if (color == InkColors.Selected)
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
        var anchor = _hits.First(h => h.id == button).rect;
        _menu.Show(this, new Point(anchor.Left, anchor.Top), ToolStripDropDownDirection.AboveRight);
    }

    private Color LineColor => InkColors.Selected.For(_selected ?? PointerStyles.Saved);
}

/// Builds pointer thumbnails off the UI thread (decoding the big hand pictures takes a moment).
internal static class Thumbnails
{
    public static event Action<string, Bitmap>? Ready;
    private static readonly HashSet<string> Requested = new();
    private static int _generation; // goes up when the pictures are reloaded

    /// Starts building a thumbnail, once per pointer until <see cref="Forget"/>. The laser dot has none: it is drawn directly.
    public static void Request(string id)
    {
        if (PointerStyles.Find(id) is not { IsLaser: false } style)
        {
            return;
        }
        int generation;
        lock (Requested)
        {
            if (!Requested.Add(id)) return;
            generation = _generation;
        }
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                using var asset = HandAsset.Load(style);
                if (asset == null) return;
                var thumbnail = asset.Thumbnail(64);
                lock (Requested)
                {
                    if (generation == _generation) Ready?.Invoke(id, thumbnail); // or it may show the old picture
                }
            }
            catch (Exception e)
            {
                Log.Write($"no thumbnail for {id}: {e.Message}"); // out of memory, for example; it must not end the app
            }
        });
    }

    /// Every thumbnail can be requested again, and any still being built are dropped.
    public static void Forget()
    {
        lock (Requested)
        {
            _generation++;
            Requested.Clear();
        }
    }

    public static void RequestAll()
    {
        foreach (var s in PointerStyles.All) Request(s.Id);
    }
}
