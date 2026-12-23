using System.Reflection;

namespace TinyHands.Tests;

/// Builds the window without showing it, and uses its controls.
[Apartment(ApartmentState.STA)]
public class SettingsWindowTests : AppFolderTests
{
    private readonly List<string> _picked = [];
    private SettingsWindow _window = null!;

    [SetUp]
    public void Open()
    {
        _picked.Clear();
        _window = new SettingsWindow(style => _picked.Add(style.Id));
    }

    [TearDown]
    public void Close() => _window.Dispose();

    private T Find<T>(string name) where T : Control => (T)_window.Controls.Find(name, searchAllChildren: true).Single();
    private ComboBox List(string name) => Find<ComboBox>(name);
    private CheckBox Check(string name) => Find<CheckBox>(name);

    [Test]
    public void Opening_it_changes_nothing()
    {
        Assert.That(File.Exists(InAppFolder("settings.json")), Is.False, "nothing was saved");
        Assert.That(_picked, Is.Empty);
    }

    [Test]
    public void Shows_the_current_settings()
    {
        Assert.Multiple(() =>
        {
            Assert.That(List("Draw with").Text, Is.EqualTo("Solid line"));
            Assert.That(List("Line color").Text, Is.EqualTo("Match the pointer"));
            Assert.That(List("Line thickness").Text, Is.EqualTo("Medium"));
            Assert.That(List("Drawings fade after").Text, Is.EqualTo("4.5 seconds"));
            Assert.That(Find<TrackBar>("Size").Value, Is.EqualTo(13));
            Assert.That(Check("Play for hands").Checked, Is.True);
            Assert.That(Check("Play for the laser dot").Checked, Is.False);
        });
    }

    [Test]
    public void Choices_apply_at_once()
    {
        List("Draw with").SelectedItem = "Yellow highlighter";
        List("Line color").SelectedItem = "Blue";
        List("Line thickness").SelectedItem = "Thin";
        List("Drawings fade after").SelectedItem = "Never";
        Find<TrackBar>("Size").Value = 24;
        Assert.Multiple(() =>
        {
            Assert.That(Settings.Current.Highlighter, Is.True);
            Assert.That(Settings.Current.InkColor, Is.EqualTo("blue"));
            Assert.That(Settings.Current.LineThickness, Is.EqualTo("thin"));
            Assert.That(Settings.Current.FadeSeconds, Is.Zero);
            Assert.That(Settings.Current.PointerSize, Is.EqualTo(0.24));
        });
        Settings.Load();
        Assert.That(Settings.Current.InkColor, Is.EqualTo("blue"), "saved");
    }

    [Test]
    public void Lists_the_checkboxes_in_order()
    {
        Assert.That(_window.Controls[0].Controls.OfType<CheckBox>().Select(c => c.Text), Is.EqualTo(new[]
        {
            "Show shadow", "Bamboo handle", "Play for hands", "Play for the laser dot",
            "Show the toolbar while the pointer is on", "Hide the toolbar from screen shares and recordings",
            "Hold Alt to click for real", "Double-tap Shift to click through",
            "Use the hand as the normal mouse, and hold Alt to draw", "Start with Windows",
        }));
    }

    [TestCase("Show shadow", nameof(Settings.ShowShadow))]
    [TestCase("Bamboo handle", nameof(Settings.BambooHandle))]
    [TestCase("Play for hands", nameof(Settings.HandSound))]
    [TestCase("Play for the laser dot", nameof(Settings.LaserSound))]
    [TestCase("Show the toolbar while the pointer is on", nameof(Settings.ShowToolbar))]
    [TestCase("Hide the toolbar from screen shares and recordings", nameof(Settings.HideToolbarFromViewers))]
    [TestCase("Hold Alt to click for real", nameof(Settings.AltClicksThrough))]
    [TestCase("Double-tap Shift to click through", nameof(Settings.DoubleShiftClickThrough))]
    [TestCase("Use the hand as the normal mouse, and hold Alt to draw", nameof(Settings.HandAsMouse))]
    public void Each_checkbox_changes_its_own_setting(string text, string setting)
    {
        var changed = TestSetup.SwitchesChangedBy(() => Check(text).Checked = !Check(text).Checked);
        Assert.That(changed, Is.EqualTo(new[] { setting }));
    }

    [Test]
    public void Choosing_a_pointer_switches_to_it()
    {
        // Whichever one isn't selected: which hands there are depends on whether the art was fetched.
        var other = PointerStyles.All.First(s => s.Id != Settings.Current.ChosenPointer().Id);
        List("Pointer").SelectedItem = other.Title;
        Assert.That(_picked, Is.EqualTo(new[] { other.Id }));
    }

    [Test]
    public void Follows_changes_made_elsewhere()
    {
        Settings.Update(s => { s.Highlighter = true; s.InkColor = "red"; s.LineThickness = "thick"; s.ShowShadow = false; });
        Assert.Multiple(() =>
        {
            Assert.That(List("Draw with").Text, Is.EqualTo("Yellow highlighter"));
            Assert.That(List("Line color").Text, Is.EqualTo("Red"));
            Assert.That(List("Line thickness").Text, Is.EqualTo("Thick"));
            Assert.That(Check("Show shadow").Checked, Is.False);
        });
    }

    [Test]
    public void A_hand_edited_fade_time_is_shown_and_kept()
    {
        Settings.Update(s => s.FadeSeconds = 7);
        Assert.That(List("Drawings fade after").Text, Is.EqualTo("7 seconds"));
        Check("Show shadow").Checked = false;
        Assert.That(Settings.Current.FadeSeconds, Is.EqualTo(7));
    }

    [Test]
    public void Shows_the_version_without_the_commit()
    {
        Assert.That(Find<Label>("Version").Text, Does.Match(@"^\d+\.\d+\.\d+$"));
    }

    [TestCase("TinyHands on GitHub", "https://github.com/ydango/TinyHandsWindows")]
    [TestCase("Releases and downloads", "https://github.com/ydango/TinyHandsWindows/releases")]
    public void A_link_opens_its_page(string text, string url)
    {
        var open = About.Open;
        var opened = new List<string>();
        About.Open = opened.Add;
        try
        {
            Click(Find<LinkLabel>(text));
        }
        finally
        {
            About.Open = open;
        }
        Assert.That(opened, Is.EqualTo(new[] { url }));
    }

    /// A LinkLabel has no PerformClick, so this raises the event that a click on the link raises.
    private static void Click(LinkLabel link) =>
        typeof(LinkLabel).GetMethod("OnLinkClicked", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(link, [new LinkLabelLinkClickedEventArgs(link.Links[0])]);

    [Test]
    public void A_closed_window_stops_listening()
    {
        _window.Dispose();
        Assert.DoesNotThrow(() => Settings.Update(s => s.InkColor = "red"));
    }
}
