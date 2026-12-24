namespace TinyHands.Tests;

/// Fills the menu without showing it, and clicks its items. A path such as "Pointer/Reload pointers" names an item in a submenu.
[Apartment(ApartmentState.STA)]
public class TrayMenuTests : AppFolderTests
{
    private readonly FakeApp _app = new();
    private OwnRegistryKey _registry = null!;
    private ContextMenuStrip _menu = null!;

    [SetUp]
    public void Open()
    {
        _app.Reset();
        _registry = new OwnRegistryKey();
        _menu = new ContextMenuStrip();
        TrayMenu.Fill(_menu, _app);
    }

    [TearDown]
    public void Close()
    {
        _menu.Dispose();
        _registry.Dispose();
    }

    /// What happens each time the user opens the menu.
    private void Reopen() => TrayMenu.Fill(_menu, _app);

    private ToolStripMenuItem Item(string path)
    {
        var items = _menu.Items;
        ToolStripMenuItem? found = null;
        foreach (var text in path.Split('/'))
        {
            found = items.OfType<ToolStripMenuItem>().Single(i => i.Text == text);
            items = found.DropDownItems;
        }
        return found!;
    }

    private void Click(string path) => Item(path).PerformClick();

    private string[] Texts(string submenu) => [.. Item(submenu).DropDownItems.OfType<ToolStripMenuItem>().Select(i => i.Text!)];

    private string[] Ticked(string submenu) =>
        [.. Item(submenu).DropDownItems.OfType<ToolStripMenuItem>().Where(i => i.Checked).Select(i => i.Text!)];

    [Test]
    public void Opening_it_changes_nothing()
    {
        Assert.That(File.Exists(InAppFolder("settings.json")), Is.False, "nothing was saved");
        Assert.That(_app.Calls, Is.Empty);
    }

    [Test]
    public void Shows_everything_in_order()
    {
        Assert.That(_menu.Items.OfType<ToolStripMenuItem>().Select(i => i.Text), Is.EqualTo(new[]
        {
            "Turn pointer on", "Clear drawing", "Undo", "Pointer", "Tap sound", "Pointer size", "Draw with", "Line color", "Line thickness",
            "Drawings fade after", "Options", "Share one window", "Settings…", "How to use", "Quit TinyHands",
        }));
        Assert.That(Item("Turn pointer on").ShortcutKeyDisplayString, Is.EqualTo("Ctrl+Alt+H"));
        Assert.That(Item("Clear drawing").ShortcutKeyDisplayString, Is.EqualTo("Ctrl+Alt+X"));
        Assert.That(Item("Undo").ShortcutKeyDisplayString, Is.EqualTo("Ctrl+Alt+Z"));
    }

    [Test]
    public void Opening_it_again_shows_the_current_state_once()
    {
        int count = _menu.Items.Count;
        _app.IsOn = true;
        Settings.Update(s => s.ShowShadow = false);
        Reopen();
        Assert.That(_menu.Items, Has.Count.EqualTo(count));
        Assert.That(_menu.Items[0].Text, Is.EqualTo("Turn pointer off"));
        Assert.That(Item("Options/Show shadow").Checked, Is.False);
    }

    [TestCase("Turn pointer on", "Toggle")]
    [TestCase("Clear drawing", "ClearDrawing")]
    [TestCase("Undo", "Undo")]
    [TestCase("Pointer/Reload pointers", "ReloadPointers")]
    [TestCase("Settings…", "OpenSettings")]
    [TestCase("How to use", "OpenHelp")]
    [TestCase("Quit TinyHands", "Quit")]
    public void Each_command_does_its_own_thing(string item, string call)
    {
        Click(item);
        Assert.That(_app.Calls, Is.EqualTo(new[] { call }));
    }

    [Test]
    public void Lists_every_pointer_and_ticks_the_current_one()
    {
        string[] first = ["Pin current pointer to toolbar", "Open custom hands folder…", "Reload pointers"];
        Assert.That(Texts("Pointer"), Is.EqualTo(first.Concat(PointerStyles.All.Select(s => s.Title))));
        Settings.Current.Pinned.Clear(); // or the pin above the list would be ticked too
        Reopen();
        Assert.That(Ticked("Pointer"), Is.EqualTo(new[] { _app.Style.Title }));
    }

    [Test]
    public void Choosing_a_pointer_switches_to_it()
    {
        // Whichever one isn't in use: which hands there are depends on whether the art was fetched.
        var other = PointerStyles.All.First(s => s != _app.Style);
        Click($"Pointer/{other.Title}");
        Assert.That(_app.Calls, Is.EqualTo(new[] { $"Pick {other.Id}" }));
    }

    [Test]
    public void The_current_pointer_can_be_pinned_and_unpinned()
    {
        const string pin = "Pointer/Pin current pointer to toolbar";
        Settings.Current.Pinned = ["other"];
        Reopen();
        Assert.That(Item(pin).Checked, Is.False);

        Click(pin);
        Reopen();
        Assert.That(Settings.Current.Pinned, Is.EqualTo(new[] { "other", _app.Style.Id }));
        Assert.That(Item(pin).Checked, Is.True);

        Click(pin);
        Assert.That(Settings.Current.Pinned, Is.EqualTo(new[] { "other" }));
    }

    [TestCase(PointerStyles.ClassicId, "Play for hands", true)]
    [TestCase(PointerStyles.LaserId, "Play for the laser dot", false)]
    public void The_tap_sound_is_switched_for_the_kind_of_pointer_in_use(string style, string item, bool on)
    {
        _app.Style = PointerStyles.Find(style)!;
        Reopen();
        Assert.That(Item($"Tap sound/{item}").Checked, Is.EqualTo(on));
        Click($"Tap sound/{item}");
        Assert.That(Settings.Current.SoundFor(_app.Style), Is.EqualTo(!on));
    }

    [Test]
    public void Lists_the_tap_sounds_and_ticks_the_chosen_one()
    {
        Settings.Current.HandSound = false; // or the switch above the list would be ticked too
        Settings.Current.TapSound = "none of them";
        Reopen();
        Assert.That(Texts("Tap sound").Skip(1), Is.EqualTo(TapSound.Available.Select(s => s.title)));
        Assert.That(Ticked("Tap sound"), Is.Empty);

        Click("Tap sound/Thock"); // the one that is there even without the fetched files
        Reopen();
        Assert.That(Settings.Current.TapSound, Is.EqualTo("thock"));
        Assert.That(Ticked("Tap sound"), Is.EqualTo(new[] { "Thock" }));
    }

    [TestCase("Small", 0.09)]
    [TestCase("Medium", 0.13)]
    [TestCase("Large", 0.18)]
    [TestCase("Huge", 0.24)]
    public void Sizes_apply_and_are_ticked(string size, double value)
    {
        Settings.Current.PointerSize = 0.3; // none of them
        Reopen();
        Assert.That(Ticked("Pointer size"), Is.Empty);
        Click($"Pointer size/{size}");
        Reopen();
        Assert.That(Settings.Current.PointerSize, Is.EqualTo(value));
        Assert.That(Ticked("Pointer size"), Is.EqualTo(new[] { size }));
    }

    [Test]
    public void Switches_between_a_line_and_the_highlighter()
    {
        Assert.That(Ticked("Draw with"), Is.EqualTo(new[] { "Solid line" }));
        Click("Draw with/Yellow highlighter");
        Reopen();
        Assert.That(Settings.Current.Highlighter, Is.True);
        Assert.That(Ticked("Draw with"), Is.EqualTo(new[] { "Yellow highlighter" }));
        Click("Draw with/Solid line");
        Assert.That(Settings.Current.Highlighter, Is.False);
    }

    [Test]
    public void Choosing_a_line_color_also_goes_back_to_a_line()
    {
        Assert.That(Texts("Line color"), Is.EqualTo(InkColors.All.Select(c => c.Title)));
        Assert.That(Ticked("Line color"), Is.EqualTo(new[] { "Match the pointer" }));
        Settings.Current.Highlighter = true;
        Click("Line color/Blue");
        Reopen();
        Assert.That(Settings.Current.InkColor, Is.EqualTo("blue"));
        Assert.That(Settings.Current.Highlighter, Is.False);
        Assert.That(Ticked("Line color"), Is.EqualTo(new[] { "Blue" }));
    }

    [Test]
    public void Choosing_a_line_thickness_also_goes_back_to_a_line()
    {
        Assert.That(Texts("Line thickness"), Is.EqualTo(new[] { "Thin", "Medium", "Thick" }));
        Assert.That(Ticked("Line thickness"), Is.EqualTo(new[] { "Medium" }));
        Settings.Current.Highlighter = true;
        Click("Line thickness/Thick");
        Reopen();
        Assert.That(Settings.Current.LineThickness, Is.EqualTo("thick"));
        Assert.That(Settings.Current.Highlighter, Is.False);
        Assert.That(Ticked("Line thickness"), Is.EqualTo(new[] { "Thick" }));
    }

    [Test]
    public void Fade_times_apply_and_are_ticked()
    {
        Assert.That(Ticked("Drawings fade after"), Is.EqualTo(new[] { "4.5 seconds" }));
        foreach (var (title, seconds) in Settings.FadeTimes)
        {
            Click($"Drawings fade after/{title}");
            Reopen();
            Assert.That(Settings.Current.FadeSeconds, Is.EqualTo(seconds));
            Assert.That(Ticked("Drawings fade after"), Is.EqualTo(new[] { title }));
        }
    }

    [Test]
    public void Lists_the_options_in_order()
    {
        Assert.That(Texts("Options"), Is.EqualTo(new[]
        {
            "Show shadow", "Bamboo handle", "Show toolbar", "Hide toolbar from viewers",
            "Hold Alt to click for real", "Double-tap Shift to click through", "Use the hand as the mouse", "Start with Windows",
        }));
    }

    [TestCase("Show shadow", nameof(Settings.ShowShadow))]
    [TestCase("Bamboo handle", nameof(Settings.BambooHandle))]
    [TestCase("Show toolbar", nameof(Settings.ShowToolbar))]
    [TestCase("Hide toolbar from viewers", nameof(Settings.HideToolbarFromViewers))]
    [TestCase("Hold Alt to click for real", nameof(Settings.AltClicksThrough))]
    [TestCase("Double-tap Shift to click through", nameof(Settings.DoubleShiftClickThrough))]
    [TestCase("Use the hand as the mouse", nameof(Settings.HandAsMouse))]
    public void Each_option_switches_its_own_setting_off_and_on(string text, string setting)
    {
        for (int i = 0; i < 2; i++)
        {
            bool before = Item($"Options/{text}").Checked;
            Assert.That(TestSetup.SwitchesChangedBy(() => Click($"Options/{text}")), Is.EqualTo(new[] { setting }));
            Reopen();
            Assert.That(Item($"Options/{text}").Checked, Is.EqualTo(!before));
        }
    }

    [Test]
    public void There_is_nothing_to_share_without_open_windows() => Assert.That(Item("Share one window").Enabled, Is.False);

    [Test]
    public void Lists_the_open_windows_and_shares_the_chosen_one()
    {
        _app.OpenWindows = [Window(1, "Slides"), Window(2, "Q&A")];
        Reopen();
        Assert.That(Texts("Share one window"), Is.EqualTo(new[] { "Slides", "Q&&A" }), "&& shows as &");
        Assert.That(Ticked("Share one window"), Is.Empty);
        Click("Share one window/Q&&A");
        Assert.That(_app.Calls, Is.EqualTo(new[] { "Share Q&A" }));
    }

    [Test]
    public void Ticks_the_shared_window_and_can_stop_sharing()
    {
        _app.OpenWindows = [Window(1, "Slides"), Window(2, "Notes")];
        _app.SharedWindow = Window(2, "its title has changed since");
        Reopen();
        Assert.That(Texts("Share one window"), Is.EqualTo(new[] { "Stop sharing", "Slides", "Notes" }));
        Assert.That(Ticked("Share one window"), Is.EqualTo(new[] { "Notes" }));
        Click("Share one window/Stop sharing");
        Assert.That(_app.Calls, Is.EqualTo(new[] { "StopSharing" }));
    }

    [Test]
    public void Long_window_titles_are_cut_short()
    {
        Assert.That(TrayMenu.MenuText(new string('a', 60)), Is.EqualTo(new string('a', 60)));
        Assert.That(TrayMenu.MenuText(new string('a', 61)), Is.EqualTo(new string('a', 59) + "…"));
    }

    private static OpenWindow Window(int handle, string title) => new((Windows.Win32.Foundation.HWND)(IntPtr)handle, title);

    [Test]
    public void Start_with_windows_is_switched_on_and_off()
    {
        const string item = "Options/Start with Windows";
        Assert.That(Item(item).Checked, Is.False);
        Click(item);
        Reopen();
        Assert.That(StartWithWindows.IsOn, Is.True);
        Assert.That(Item(item).Checked, Is.True);
        Click(item);
        Assert.That(StartWithWindows.IsOn, Is.False);
    }

    /// Stands in for the app, and notes what the menu asks of it.
    private sealed class FakeApp : ITrayMenuHost
    {
        public List<string> Calls { get; } = [];
        public bool IsOn { get; set; }
        public PointerStyle Style { get; set; } = null!;
        public OpenWindow? SharedWindow { get; set; }
        public IReadOnlyList<OpenWindow> OpenWindows { get; set; } = [];
        public void Share(OpenWindow window) => Calls.Add($"{nameof(Share)} {window.Title}");
        public void StopSharing() => Calls.Add(nameof(StopSharing));

        public void Reset()
        {
            Calls.Clear();
            IsOn = false;
            SharedWindow = null;
            OpenWindows = [];
            Style = Settings.Current.ChosenPointer();
        }

        public void Toggle() => Calls.Add(nameof(Toggle));
        public void ClearDrawing() => Calls.Add(nameof(ClearDrawing));
        public void Undo() => Calls.Add(nameof(Undo));
        public void Pick(PointerStyle style) => Calls.Add($"{nameof(Pick)} {style.Id}");
        public void ReloadPointers() => Calls.Add(nameof(ReloadPointers));
        public void OpenSettings() => Calls.Add(nameof(OpenSettings));
        public void OpenHelp() => Calls.Add(nameof(OpenHelp));
        public void Quit() => Calls.Add(nameof(Quit));
    }
}
