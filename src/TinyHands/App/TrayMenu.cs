using System.Diagnostics;

namespace TinyHands;

/// What the menu needs from the app. An interface, so that the tests can use the menu without starting the whole app.
internal interface ITrayMenuHost
{
    bool IsOn { get; }
    PointerStyle Style { get; }
    bool SoundOn { get; }
    void Toggle();
    void ClearDrawing();
    void Pick(PointerStyle style);
    void SetSound(bool on);
    void ReloadPointers();
    void OpenSettings();
    void Quit();
}

/// The tray icon's right-click menu. Rebuilt each time it opens, so it always shows current settings.
internal static class TrayMenu
{
    private static readonly (string Title, double Size)[] Sizes = { ("Small", 0.09), ("Medium", 0.13), ("Large", 0.18), ("Huge", 0.24) };

    public static void Fill(ContextMenuStrip menu, ITrayMenuHost app)
    {
        var settings = Settings.Current;
        var style = app.Style;
        menu.Items.Clear();

        menu.Items.Add(new ToolStripMenuItem(app.IsOn ? "Turn pointer off" : "Turn pointer on", null, (_, _) => app.Toggle())
        { ShortcutKeyDisplayString = "Ctrl+Alt+H", Font = new Font(menu.Font, FontStyle.Bold) });
        menu.Items.Add(new ToolStripMenuItem("Clear drawing", null, (_, _) => app.ClearDrawing()) { ShortcutKeyDisplayString = "Ctrl+Alt+X" });
        menu.Items.Add(new ToolStripSeparator());

        var pointer = new ToolStripMenuItem("Pointer");
        // First, because the list of hands is long enough to run off a small screen.
        pointer.DropDownItems.Add(new ToolStripMenuItem("Pin current pointer to toolbar", null, (_, _) => TogglePin(style))
        { Checked = settings.Pinned.Contains(style.Id) });
        pointer.DropDownItems.Add(new ToolStripMenuItem("Open custom hands folder…", null, (_, _) => OpenCustomFolder()));
        pointer.DropDownItems.Add(new ToolStripMenuItem("Reload pointers", null, (_, _) => app.ReloadPointers()));
        pointer.DropDownItems.Add(new ToolStripSeparator());
        foreach (var s in PointerStyles.All)
        {
            pointer.DropDownItems.Add(new ToolStripMenuItem(s.Title, null, (_, _) => app.Pick(s)) { Checked = style.Id == s.Id });
        }
        menu.Items.Add(pointer);

        var sound = new ToolStripMenuItem("Tap sound");
        sound.DropDownItems.Add(new ToolStripMenuItem(style.IsLaser ? "Play for the laser dot" : "Play for hands", null,
            (_, _) => app.SetSound(!app.SoundOn))
        { Checked = app.SoundOn });
        sound.DropDownItems.Add(new ToolStripSeparator());
        foreach (var (id, title) in TapSound.Available)
        {
            sound.DropDownItems.Add(new ToolStripMenuItem(title, null, (_, _) => TapSound.Choose(id)) { Checked = settings.TapSound == id });
        }
        menu.Items.Add(sound);

        var size = new ToolStripMenuItem("Pointer size");
        foreach (var (title, value) in Sizes)
        {
            size.DropDownItems.Add(new ToolStripMenuItem(title, null, (_, _) => Settings.Update(s => s.PointerSize = value))
            { Checked = Math.Abs(settings.PointerSize - value) < 0.005 });
        }
        menu.Items.Add(size);

        var pen = new ToolStripMenuItem("Draw with");
        pen.DropDownItems.Add(new ToolStripMenuItem("Solid line", null, (_, _) => TrayApp.SetHighlighter(false)) { Checked = !settings.Highlighter });
        pen.DropDownItems.Add(new ToolStripMenuItem("Yellow highlighter", null, (_, _) => TrayApp.SetHighlighter(true)) { Checked = settings.Highlighter });
        menu.Items.Add(pen);

        var color = new ToolStripMenuItem("Line color");
        foreach (var c in InkColors.All)
        {
            color.DropDownItems.Add(new ToolStripMenuItem(c.Title, Shapes.Swatch(c.For(style)), (_, _) => TrayApp.PickInk(c)) { Checked = c == Settings.Current.ChosenInk() });
        }
        menu.Items.Add(color);

        var fade = new ToolStripMenuItem("Drawings fade after");
        foreach (var (title, value) in Settings.FadeTimes)
        {
            fade.DropDownItems.Add(new ToolStripMenuItem(title, null, (_, _) => Settings.Update(s => s.FadeSeconds = value))
            { Checked = Math.Abs(settings.FadeSeconds - value) < 0.01 });
        }
        menu.Items.Add(fade);

        var options = new ToolStripMenuItem("Options");
        options.DropDownItems.Add(Check("Show shadow", settings.ShowShadow, v => Settings.Update(s => s.ShowShadow = v)));
        options.DropDownItems.Add(Check("Bamboo handle", settings.BambooHandle, v => Settings.Update(s => s.BambooHandle = v)));
        options.DropDownItems.Add(Check("Show toolbar", settings.ShowToolbar, v => Settings.Update(s => s.ShowToolbar = v)));
        options.DropDownItems.Add(Check("Hold Alt to click for real", settings.AltClicksThrough, v => Settings.Update(s => s.AltClicksThrough = v)));
        options.DropDownItems.Add(Check("Double-tap Shift to click through", settings.DoubleShiftClickThrough, v => Settings.Update(s => s.DoubleShiftClickThrough = v)));
        options.DropDownItems.Add(new ToolStripSeparator());
        options.DropDownItems.Add(AppPackage.IsPackaged
            ? new ToolStripMenuItem("Start with Windows…", null, (_, _) => AppPackage.OpenStartupSettings())
            : Check("Start with Windows", StartWithWindows.IsOn, v => StartWithWindows.IsOn = v));
        menu.Items.Add(options);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Settings…", null, (_, _) => app.OpenSettings()));
        menu.Items.Add(new ToolStripMenuItem("How to use", null, (_, _) => ShowHelp()));
        menu.Items.Add(new ToolStripMenuItem("Quit TinyHands", null, (_, _) => app.Quit()));
    }

    private static ToolStripMenuItem Check(string text, bool value, Action<bool> set) =>
        new(text, null, (_, _) => set(!value)) { Checked = value };

    private static void TogglePin(PointerStyle style) =>
        Settings.Update(s =>
        {
            if (!s.Pinned.Remove(style.Id)) s.Pinned.Add(style.Id);
        });

    private static void OpenCustomFolder()
    {
        Directory.CreateDirectory(PointerStyles.CustomDirectory);
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"\"{PointerStyles.CustomDirectory}\"") { UseShellExecute = true });
    }

    private static void ShowHelp() =>
        MessageBox.Show(
            "Click the tray icon, or press Ctrl+Alt+H, to turn the pointer on or off.\n\n" +
            "Click — tap (nothing underneath gets clicked)\n" +
            "Hold and drag — draw on the screen\n" +
            "Hold Ctrl while drawing a line — add an arrowhead\n" +
            "Hold Shift while drawing — switch that line to the highlighter (or back to a line)\n" +
            "Pen button on the toolbar — switch between a line and a yellow highlighter\n" +
            "Color button on the toolbar — choose the line's color\n" +
            "Hold Alt while clicking — click for real\n" +
            "Double-tap Shift — let every click through, until you double-tap again\n" +
            "Ctrl+Alt+X — clear the drawing\n" +
            "Esc — clear everything and turn the pointer off\n\n" +
            "Custom hands: drop a PNG of a hand on a stick (fingertip up, transparent background) " +
            "into the custom hands folder and choose Reload pointers.\n\n" +
            "Automation: Start-Process tinyhands://toggle  (also on, off, clear, style/<id>, sound/on|off|toggle, pen/line|highlighter|toggle)",
            "TinyHands", MessageBoxButtons.OK, MessageBoxIcon.Information);
}
