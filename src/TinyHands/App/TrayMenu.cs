using System.Diagnostics;

namespace TinyHands;

/// What the menu needs from the app. An interface, so that the tests can use the menu without starting the whole app.
internal interface ITrayMenuHost
{
    bool IsOn { get; }
    PointerStyle Style { get; }
    void Toggle();
    void ClearDrawing();
    void Undo();
    void Pick(PointerStyle style);
    void ReloadPointers();
    void OpenSettings();
    void OpenHelp();

    /// The window being shared through <see cref="SharedView"/>, if any.
    OpenWindow? SharedWindow { get; }
    IReadOnlyList<OpenWindow> OpenWindows { get; }
    void Share(OpenWindow window);
    void StopSharing();
    void Quit();
}

/// The tray icon's right-click menu. Rebuilt each time it opens, so it always shows current settings.
internal static class TrayMenu
{
    private static readonly (string Title, double Size)[] Sizes = { ("Small", 0.09), ("Medium", 0.13), ("Large", 0.18), ("Huge", 0.24) };

    private const int MaxTitle = 60;

    public static void Fill(ContextMenuStrip menu, ITrayMenuHost app)
    {
        var settings = Settings.Current;
        var style = app.Style;
        menu.Items.Clear();

        menu.Items.Add(new ToolStripMenuItem(app.IsOn ? "Turn pointer off" : "Turn pointer on", null, (_, _) => app.Toggle())
        { ShortcutKeyDisplayString = "Ctrl+Alt+H", Font = new Font(menu.Font, FontStyle.Bold) });
        menu.Items.Add(new ToolStripMenuItem("Clear drawing", null, (_, _) => app.ClearDrawing()) { ShortcutKeyDisplayString = "Ctrl+Alt+X" });
        menu.Items.Add(new ToolStripMenuItem("Undo", null, (_, _) => app.Undo()) { ShortcutKeyDisplayString = "Ctrl+Alt+Z" });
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
        sound.DropDownItems.Add(Check(Options.SoundFor(style)));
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

        var thickness = new ToolStripMenuItem("Line thickness");
        foreach (var t in LineThicknesses.All)
        {
            thickness.DropDownItems.Add(new ToolStripMenuItem(t.Title, null, (_, _) => TrayApp.PickThickness(t)) { Checked = t == settings.ChosenThickness() });
        }
        menu.Items.Add(thickness);

        var fade = new ToolStripMenuItem("Drawings fade after");
        foreach (var (title, value) in Settings.FadeTimes)
        {
            fade.DropDownItems.Add(new ToolStripMenuItem(title, null, (_, _) => Settings.Update(s => s.FadeSeconds = value))
            { Checked = Math.Abs(settings.FadeSeconds - value) < 0.01 });
        }
        menu.Items.Add(fade);

        var options = new ToolStripMenuItem("Options");
        foreach (var option in Options.ForPointer.Concat(Options.ForUse))
        {
            options.DropDownItems.Add(Check(option));
        }
        options.DropDownItems.Add(new ToolStripSeparator());
        options.DropDownItems.Add(AppPackage.IsPackaged
            ? new ToolStripMenuItem("Start with Windows…", null, (_, _) => AppPackage.OpenStartupSettings())
            : Check(Options.StartWithWindows));
        menu.Items.Add(options);
        menu.Items.Add(ShareMenu(app));

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Settings…", null, (_, _) => app.OpenSettings()));
        menu.Items.Add(new ToolStripMenuItem("How to use", null, (_, _) => app.OpenHelp()));
        menu.Items.Add(new ToolStripMenuItem("Quit TinyHands", null, (_, _) => app.Quit()));
    }

    /// The other apps' windows, to share one of them with the hand on it.
    private static ToolStripMenuItem ShareMenu(ITrayMenuHost app)
    {
        var share = new ToolStripMenuItem("Share one window");
        if (app.SharedWindow != null)
        {
            share.DropDownItems.Add(new ToolStripMenuItem("Stop sharing", null, (_, _) => app.StopSharing()));
            share.DropDownItems.Add(new ToolStripSeparator());
        }
        foreach (var window in app.OpenWindows)
        {
            share.DropDownItems.Add(new ToolStripMenuItem(MenuText(window.Title), null, (_, _) => app.Share(window)) { Checked = window.Hwnd == app.SharedWindow?.Hwnd });
        }
        share.Enabled = share.DropDownItems.Count > 0;
        return share;
    }

    /// A window's title, short enough for the menu. "&&" shows as one "&"; a single one would underline the next letter.
    internal static string MenuText(string title) =>
        (title.Length > MaxTitle ? title[..(MaxTitle - 1)].TrimEnd() + "…" : title).Replace("&", "&&");

    private static ToolStripMenuItem Check(Option option)
    {
        bool on = option.IsOn();
        return new(option.MenuTitle, null, (_, _) => option.Set(!on)) { Checked = on };
    }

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
}
