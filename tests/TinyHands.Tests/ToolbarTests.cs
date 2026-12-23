using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TinyHands.Tests;

/// The toolbar's buttons, without showing it. The end-to-end tests click the real one.
[Apartment(ApartmentState.STA)]
public class ToolbarTests
{
    private static readonly Rectangle WorkArea = new(100, 50, 1600, 900);
    private readonly Func<bool> _hasContrastTheme = AccessibilitySettings.HasContrastTheme;
    private readonly Func<float> _textSize = AccessibilitySettings.TextSize;
    private Toolbar _bar = null!;

    [SetUp]
    public void Open()
    {
        TestSetup.Reset().Pinned = [PointerStyles.ClassicId, PointerStyles.LaserId];
        _bar = new Toolbar();
        _ = _bar.Handle;
        _bar.SetSelected(PointerStyles.Find(PointerStyles.ClassicId)!);
        _bar.PlaceOn(WorkArea);
    }

    [TearDown]
    public void Close()
    {
        _bar.Dispose();
        (AccessibilitySettings.HasContrastTheme, AccessibilitySettings.TextSize) = (_hasContrastTheme, _textSize);
        TestSetup.Reset();
    }

    private string[] Ids => [.. _bar.Buttons.Select(b => b.Button.Id)];
    private ToolbarButton Button(string id) => _bar.Buttons.Single(b => b.Button.Id == id).Button;

    [Test]
    public void Shows_the_pinned_pointers_and_then_the_tools() =>
        Assert.That(Ids, Is.EqualTo(new[] { "classic", "laser", Toolbar.MoreId, Toolbar.PenId, Toolbar.InkId, Toolbar.SoundId, Toolbar.ExitId }));

    [Test]
    public void A_pointer_in_use_that_is_not_pinned_comes_first()
    {
        Settings.Current.Pinned = [PointerStyles.LaserId];
        _bar.SetSelected(PointerStyles.Find(PointerStyles.ClassicId)!);
        Assert.That(Ids.Take(3), Is.EqualTo(new[] { "classic", "laser", Toolbar.MoreId }));
    }

    [TestCase(null)]
    [TestCase("A hint that needs some room")]
    public void The_buttons_fit_side_by_side_and_the_toolbar_is_centred_at_the_bottom(string? hint)
    {
        if (hint != null) _bar.ShowHint(hint, 60000);
        var areas = _bar.Buttons.Select(b => b.Area).ToList();
        Assert.That(areas, Has.All.Matches<Rectangle>(_bar.ClientRectangle.Contains));
        Assert.That(areas.Zip(areas.Skip(1)).All(pair => pair.First.Right < pair.Second.Left), Is.True, "from left to right, not touching");
        Assert.That(_bar.Left + _bar.Width / 2, Is.EqualTo(WorkArea.Left + WorkArea.Width / 2).Within(1));
        Assert.That(_bar.Bottom, Is.LessThan(WorkArea.Bottom).And.GreaterThan(WorkArea.Bottom - 100));
    }

    [Test]
    public void A_hint_makes_room_for_itself_to_the_left_of_the_buttons()
    {
        int before = _bar.Buttons[0].Area.Left;
        _bar.ShowHint("A hint", 60000);
        Assert.That(_bar.Buttons[0].Area.Left, Is.GreaterThan(before + 20));
    }

    [Test]
    public void Larger_text_makes_the_hint_larger()
    {
        AccessibilitySettings.TextSize = () => 1;
        _bar.ShowHint("A hint that needs some room", 60000);
        int before = _bar.Buttons[0].Area.Left;
        AccessibilitySettings.TextSize = () => 2;
        _bar.Relayout();
        Assert.That(_bar.Buttons[0].Area.Left, Is.GreaterThan(before * 1.6));
    }

    [Test]
    public void A_hint_too_long_for_the_screen_gets_more_lines()
    {
        var small = new Rectangle(0, 0, 1024, 768);
        _bar.PlaceOn(small);
        int oneLine = _bar.Height;
        AccessibilitySettings.TextSize = () => 2.25f;
        _bar.ShowHint(Messages.PointerOn(true).Hint!.Text, 60000);
        Assert.That(small.Contains(_bar.Bounds), Is.True, $"{_bar.Bounds}");
        Assert.That(_bar.Height, Is.GreaterThan(oneLine));
        Assert.That(_bar.Buttons.Select(b => b.Area), Has.All.Matches<Rectangle>(_bar.ClientRectangle.Contains));
    }

    [Test]
    public void Uses_the_colours_of_a_contrast_theme_while_one_is_on()
    {
        Color Background()
        {
            using var picture = new Bitmap(_bar.Width, _bar.Height);
            _bar.DrawToBitmap(picture, new Rectangle(Point.Empty, _bar.Size));
            return picture.GetPixel(_bar.Buttons[0].Area.Left / 2, _bar.Height / 2); // left of the buttons
        }
        AccessibilitySettings.HasContrastTheme = () => false;
        _bar.Relayout();
        var normal = Background();
        AccessibilitySettings.HasContrastTheme = () => true;
        _bar.Relayout();
        Assert.That(Background().ToArgb(), Is.EqualTo(SystemColors.Window.ToArgb()));
        AccessibilitySettings.HasContrastTheme = () => false;
        _bar.Relayout();
        Assert.That(Background(), Is.EqualTo(normal));
    }

    [Test]
    public void Closing_it_while_a_hint_shows_is_fine()
    {
        Exception? error = null;
        void Keep(object sender, ThreadExceptionEventArgs e) => error = e.Exception;
        Application.ThreadException += Keep; // otherwise Windows Forms shows a box and waits
        try
        {
            _bar.SetClickThrough(true);
            _bar.ShowHint("A hint", 1);
            _bar.Dispose();

            using var later = new System.Windows.Forms.Timer { Interval = 100 }; // well after the hint's own timer
            bool done = false;
            later.Tick += (_, _) => done = true;
            later.Start();
            Desktop.Eventually(() => { Application.DoEvents(); return done; }, "the hint's time is over");
        }
        finally
        {
            Application.ThreadException -= Keep;
        }
        Assert.That(error, Is.Null);
    }

    [Test]
    public void Each_button_does_its_own_thing()
    {
        var did = new List<string>();
        _bar.Pick += style => did.Add(style.Id);
        _bar.TogglePen += () => did.Add("pen");
        _bar.ToggleSound += () => did.Add("sound");
        _bar.ExitPointer += () => did.Add("exit");
        foreach (var (area, _) in _bar.Buttons.Where(b => b.Button.Id is not (Toolbar.MoreId or Toolbar.InkId))) // those open a menu
        {
            _bar.ButtonAt(new Point(area.X + area.Width / 2, area.Y + area.Height / 2))!.Click();
        }
        Assert.That(did, Is.EqualTo(new[] { "classic", "laser", "pen", "sound", "exit" }));
    }

    [Test]
    public void There_is_nothing_to_click_between_the_buttons() =>
        Assert.That(_bar.ButtonAt(new Point(_bar.Buttons[0].Area.Right + 1, _bar.Height / 2)), Is.Null);

    [Test]
    public void The_pointer_and_pen_in_use_are_lit()
    {
        string[] Lit() => [.. _bar.Buttons.Where(b => b.Button.IsOn()).Select(b => b.Button.Id)];
        Assert.That(Lit(), Is.EqualTo(new[] { "classic" }));
        Settings.Current.Highlighter = true;
        _bar.SetSelected(PointerStyles.Find(PointerStyles.LaserId)!);
        Assert.That(Lit(), Is.EqualTo(new[] { "laser", Toolbar.PenId }));
    }

    [Test]
    public void Every_button_says_what_a_click_will_do_now()
    {
        Assert.That(_bar.Buttons.Select(b => b.Button.Tip()), Has.All.Not.Empty);
        Assert.That(_bar.Buttons.Select(b => b.Button.Tip()), Is.Unique);
        Assert.That(Button("classic").Tip(), Is.EqualTo("Classic"));

        Settings.Current.InkColor = "red";
        Assert.That(Button(Toolbar.InkId).Tip(), Is.EqualTo("Line color: red"));
        _bar.SetSoundOn(true);
        Assert.That(Button(Toolbar.SoundId).Tip(), Does.StartWith("Mute"));
        _bar.SetSoundOn(false);
        Assert.That(Button(Toolbar.SoundId).Tip(), Does.StartWith("Unmute"));
        Settings.Current.Highlighter = true;
        Assert.That(Button(Toolbar.PenId).Tip(), Does.Contain("solid line"));
    }

    [Test]
    public void It_and_its_menu_can_be_hidden_from_viewers_and_shown_again()
    {
        _ = _bar.OpenMenu.Handle;
        Assert.That(HiddenFromViewers(), Is.EqualTo((false, false)));
        Settings.Current.HideToolbarFromViewers = true;
        _bar.ShowOrHideFromViewers();
        Assert.That(HiddenFromViewers(), Is.EqualTo((true, true)));
        Settings.Current.HideToolbarFromViewers = false;
        _bar.ShowOrHideFromViewers();
        Assert.That(HiddenFromViewers(), Is.EqualTo((false, false)));
    }

    [Test]
    public void It_starts_hidden_from_viewers_if_that_is_the_setting()
    {
        Settings.Current.HideToolbarFromViewers = true;
        using var bar = new Toolbar();
        Assert.That((IsHiddenFromViewers(bar), IsHiddenFromViewers(bar.OpenMenu)), Is.EqualTo((true, true)));
    }

    private (bool Toolbar, bool Menu) HiddenFromViewers() => (IsHiddenFromViewers(_bar), IsHiddenFromViewers(_bar.OpenMenu));

    private static bool IsHiddenFromViewers(Control window) =>
        PInvoke.GetWindowDisplayAffinity((HWND)window.Handle, out uint who) && who == (uint)WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE;

    [Test]
    public void Every_button_has_a_picture()
    {
        using var picture = new Bitmap(_bar.Width, _bar.Height);
        _bar.DrawToBitmap(picture, new Rectangle(Point.Empty, _bar.Size));
        foreach (var (area, button) in _bar.Buttons)
        {
            var colors = new HashSet<Color>();
            var middle = Rectangle.Inflate(area, -area.Width / 5, -area.Height / 5); // away from the edge of a lit button
            for (int x = middle.Left; x < middle.Right; x++)
            {
                for (int y = middle.Top; y < middle.Bottom; y++) colors.Add(picture.GetPixel(x, y));
            }
            Assert.That(colors, Has.Count.GreaterThan(1), button.Id);
        }
    }
}
