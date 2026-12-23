using System.Drawing.Drawing2D;

namespace TinyHands;

/// The settings window. A change applies at once, so there is nothing to save or cancel, and a change
/// made elsewhere (the tray menu, the toolbar, a command) shows up here too.
internal sealed class SettingsWindow : Form
{
    private readonly TableLayoutPanel _grid = new() { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
    private readonly List<Action> _controlUpdates = [];
    private bool _updatingControls;

    /// A drop-down list opened (true) or closed (false). It is a window of its own, often reaching outside this one.
    public event Action<bool>? ListOpenChanged;

    /// `pick` switches to another pointer.
    public SettingsWindow(Action<PointerStyle> pick)
    {
        SuspendLayout();
        Text = "TinyHands settings";
        Font = SystemFonts.MessageBoxFont ?? Font;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Padding = new Padding(16, 8, 16, 14);

        AddHeading("Pointer");
        AddChoice("Pointer", () => PointerStyles.All.Select(s => (s.Title, s.Id)), () => Settings.Current.ChosenPointer().Id,
            id => { if (PointerStyles.Find(id) is { } style) pick(style); });
        AddSize();
        AddCheck("Show shadow", () => Settings.Current.ShowShadow, v => Settings.Update(s => s.ShowShadow = v));
        AddCheck("Bamboo handle", () => Settings.Current.BambooHandle, v => Settings.Update(s => s.BambooHandle = v));

        AddHeading("Drawing");
        AddChoice("Draw with", () => [("Solid line", false), ("Yellow highlighter", true)], () => Settings.Current.Highlighter,
            v => Settings.Update(s => s.Highlighter = v));
        ShowSwatches(AddChoice("Line color", () => InkColors.All.Select(c => (c.Title, c.Id)), () => Settings.Current.ChosenInk().Id,
            id => Settings.Update(s => s.InkColor = id)));
        AddChoice("Drawings fade after", FadeTimes, () => Settings.Current.FadeSeconds, v => Settings.Update(s => s.FadeSeconds = v));

        AddHeading("Sound");
        AddChoice("Tap sound", () => TapSound.Available.Select(s => (s.title, s.id)), () => Settings.Current.TapSound, TapSound.Choose);
        AddCheck("Play for hands", () => Settings.Current.HandSound, v => Settings.Update(s => s.HandSound = v));
        AddCheck("Play for the laser dot", () => Settings.Current.LaserSound, v => Settings.Update(s => s.LaserSound = v));

        AddHeading("Using it");
        AddCheck("Show the toolbar while the pointer is on", () => Settings.Current.ShowToolbar, v => Settings.Update(s => s.ShowToolbar = v));
        AddCheck("Hold Alt to click for real", () => Settings.Current.AltClicksThrough, v => Settings.Update(s => s.AltClicksThrough = v));
        AddCheck("Double-tap Shift to click through", () => Settings.Current.DoubleShiftClickThrough, v => Settings.Update(s => s.DoubleShiftClickThrough = v));
        if (AppPackage.IsPackaged)
        {
            AddButton("Start with Windows…", AppPackage.OpenStartupSettings, AnchorStyles.Left);
        }
        else
        {
            AddCheck("Start with Windows", () => StartWithWindows.IsOn, v => StartWithWindows.IsOn = v);
        }

        AddHeading("About");
        AddRow("Version", new Label { Text = About.Version, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3) });
        AddLink("TinyHands on GitHub", About.HomePage);
        AddLink("Releases and downloads", About.ReleasesPage);
        CancelButton = AddButton("Close", Close, AnchorStyles.Right); // Esc closes the window too

        Controls.Add(_grid);
        ResumeLayout(performLayout: true);

        UpdateControls();
        Settings.Changed += UpdateControls;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Settings.Changed -= UpdateControls;
        base.Dispose(disposing);
    }

    // Not everything raises Settings.Changed: "Start with Windows" is in the registry, and new custom hands are files.
    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        UpdateControls();
    }

    private void UpdateControls()
    {
        _updatingControls = true;
        try
        {
            foreach (var update in _controlUpdates) update();
        }
        finally
        {
            _updatingControls = false;
        }
    }

    /// Applies a change the user made, but not one that <see cref="UpdateControls"/> made.
    private void Apply(Action change)
    {
        if (!_updatingControls) change();
    }

    /// The menu's fade times, plus the current one if it is something else (a hand-edited file).
    private static IEnumerable<(string Title, double Seconds)> FadeTimes()
    {
        double current = Settings.Current.FadeSeconds;
        return Settings.FadeTimes.Any(f => f.Seconds == current)
            ? Settings.FadeTimes
            : Settings.FadeTimes.Append(($"{current:0.##} seconds", current));
    }

    // ---- building the rows ----

    private void AddHeading(string text)
    {
        var heading = new Label { Text = text, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 12, 0, 4) };
        _grid.Controls.Add(heading);
        _grid.SetColumnSpan(heading, 2);
    }

    private void AddRow(string label, Control control)
    {
        control.Name = control.AccessibleName = label;
        _grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(12, 3, 16, 3) });
        _grid.Controls.Add(control);
    }

    /// Adds a control that needs no label, lined up with the others.
    private void AddUnlabelled(Control control)
    {
        control.Name = control.Text;
        _grid.Controls.Add(new Label { AutoSize = true }); // fills the label column
        _grid.Controls.Add(control);
    }

    private ComboBox AddChoice<T>(string label, Func<IEnumerable<(string Title, T Value)>> choices, Func<T> get, Action<T> set)
    {
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, MaxDropDownItems = 14 };
        var values = new List<T>();
        _controlUpdates.Add(() =>
        {
            if (!box.DroppedDown) // never change a list while it is open
            {
                var now = choices().ToList();
                values = now.ConvertAll(c => c.Value);
                if (!now.Select(c => c.Title).SequenceEqual(box.Items.Cast<string>()))
                {
                    box.Items.Clear();
                    box.Items.AddRange([.. now.Select(c => c.Title)]);
                }
            }
            box.SelectedIndex = Math.Max(0, values.IndexOf(get()));
        });
        box.SelectedIndexChanged += (_, _) => Apply(() => set(values[box.SelectedIndex]));
        box.DropDown += (_, _) => ListOpenChanged?.Invoke(true);
        box.DropDownClosed += (_, _) => ListOpenChanged?.Invoke(false);
        AddRow(label, box);
        return box;
    }

    private void AddCheck(string text, Func<bool> get, Action<bool> set)
    {
        var box = new CheckBox { Text = text, AutoSize = true };
        _controlUpdates.Add(() => box.Checked = get());
        box.CheckedChanged += (_, _) => Apply(() => set(box.Checked));
        AddUnlabelled(box);
    }

    private void AddSize()
    {
        var slider = new TrackBar
        {
            Minimum = (int)Math.Round(Settings.MinPointerSize * 100),
            Maximum = (int)Math.Round(Settings.MaxPointerSize * 100),
            TickStyle = TickStyle.None,
            AutoSize = false,
            Size = new Size(220, 28),
        };
        _controlUpdates.Add(() => slider.Value = Math.Clamp((int)Math.Round(Settings.Current.PointerSize * 100), slider.Minimum, slider.Maximum));
        slider.ValueChanged += (_, _) => Apply(() => Settings.Update(s => s.PointerSize = slider.Value / 100.0));
        AddRow("Size", slider);
    }

    private void AddLink(string text, string url)
    {
        var link = new LinkLabel { Text = text, AutoSize = true, Margin = new Padding(3) };
        link.LinkClicked += (_, _) => About.Open(url);
        AddUnlabelled(link);
    }

    private Button AddButton(string text, Action click, AnchorStyles side)
    {
        var button = new Button { Text = text, AutoSize = true, Anchor = side };
        button.Click += (_, _) => click();
        AddUnlabelled(button);
        return button;
    }

    /// Draws each colour next to its name.
    private void ShowSwatches(ComboBox colors)
    {
        colors.DrawMode = DrawMode.OwnerDrawFixed;
        colors.DrawItem += (_, e) =>
        {
            e.DrawBackground();
            if (e.Index >= 0)
            {
                int size = e.Bounds.Height - 4;
                var swatch = new Rectangle(e.Bounds.X + 3, e.Bounds.Y + 2, size, size);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Shapes.DrawSwatch(e.Graphics, swatch, InkColors.All[e.Index].For(Settings.Current.ChosenPointer()));
                var text = Rectangle.FromLTRB(swatch.Right + 5, e.Bounds.Y, e.Bounds.Right, e.Bounds.Bottom);
                TextRenderer.DrawText(e.Graphics, InkColors.All[e.Index].Title, e.Font, text, e.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            }
            e.DrawFocusRectangle();
        };
        _controlUpdates.Add(colors.Invalidate); // "Match the pointer" shows the current pointer's colour
    }
}
