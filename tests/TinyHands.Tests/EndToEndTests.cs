using static TinyHands.Tests.Desktop;

namespace TinyHands.Tests;

/// Runs the real app over a window that counts what reaches it, and uses the real mouse and keyboard.
/// Opt-in, because it takes over the mouse: set TINYHANDS_E2E_TESTS=1. GitHub runs it on every push.
[Category("EndToEnd")]
public class EndToEndTests : AppFolderTests
{
    private SingleInstance? _claim;
    private AppUnderneath _under = null!;
    private TrayApp _app = null!;
    private Thread _appThread = null!;
    private Point _mouseBefore;

    [OneTimeSetUp]
    public void OnlyWhenAsked()
    {
        if (Environment.GetEnvironmentVariable("TINYHANDS_E2E_TESTS") != "1")
            Assert.Ignore("takes over the mouse; set TINYHANDS_E2E_TESTS=1 to run");
        // Two running copies would both catch every click.
        _claim = SingleInstance.TryClaim();
        if (_claim == null) Assert.Fail("Quit TinyHands first.");
    }

    [OneTimeTearDown]
    public void LetOthersStart() => _claim?.Dispose();

    [SetUp]
    public void StartTheApp()
    {
        _mouseBefore = Cursor.Position;
        Settings.Current.HintShown = true;
        Settings.Current.HandSound = false;
        Settings.Current.FadeSeconds = 0;
        Settings.Current.InkColor = "green";

        _under = new AppUnderneath();
        using var ready = new ManualResetEventSlim();
        _appThread = new Thread(() =>
        {
            _app = new TrayApp();
            _app.Invoker.BeginInvoke(ready.Set);
            Application.Run(_app);
        })
        { IsBackground = true, Name = "TinyHands under test" };
        _appThread.SetApartmentState(ApartmentState.STA);
        _appThread.Start();
        Assert.That(ready.Wait(10000), Is.True, "TinyHands started");

        // Shows that simulated clicks arrive at all, and gives the window the keyboard.
        Click(_under.Middle);
        Eventually(() => _under.Presses == 1, "a click reaches the window while the pointer is off");
        _under.Forget();
    }

    [TearDown]
    public void StopTheApp()
    {
        if (_under == null) return; // never started
        try
        {
            KeepPictureOfFailure();
            ReleaseAll();
            _app?.Invoker.BeginInvoke(_app.Quit);
            bool ended = _appThread.Join(10000);
            _under.Dispose();
            Assert.That(ended, Is.True, "TinyHands quit");
            Eventually(ArrowIsVisible, "the cursor is back after quitting");
        }
        finally
        {
            CursorHider.Restore();
            Cursor.Position = _mouseBefore;
        }
    }

    // ---- clicks ----

    [Test]
    public void A_click_never_reaches_the_app_underneath()
    {
        TurnOn();
        Click(_under.Middle);
        RightClick(_under.Middle);
        _under.CatchUp();
        Assert.That((_under.Presses, _under.Releases), Is.EqualTo((0, 0)));
    }

    [Test]
    public void Alt_click_reaches_the_app_underneath_exactly_once()
    {
        TurnOn();
        MoveTo(_under.Middle);
        KeyDown(Keys.Menu);
        Press();
        Release();
        KeyUp(Keys.Menu);
        _under.CatchUp();
        Assert.That((_under.Presses, _under.Releases), Is.EqualTo((1, 1)));
    }

    [Test]
    public void Double_tapping_shift_lets_clicks_through_until_the_next_double_tap()
    {
        TurnOn();
        DoubleTapShift();
        Eventually(() => _app.Overlay.Input.ClickThrough, "click-through is on");
        Click(_under.Middle);
        _under.CatchUp();
        Assert.That(_under.Presses, Is.EqualTo(1), "goes through");

        Tap(Keys.ControlKey); // five Shifts in a row would bring up Sticky Keys
        DoubleTapShift();
        Eventually(() => !_app.Overlay.Input.ClickThrough, "click-through is off");
        Click(_under.Middle);
        _under.CatchUp();
        Assert.That(_under.Presses, Is.EqualTo(1), "a tap again");
    }

    [Test]
    public void The_hand_can_be_the_mouse_and_draw_only_while_alt_is_held()
    {
        Settings.Current.HandAsMouse = true;
        TurnOn();
        Assert.That(Toolbar(t => t.HintText), Is.EqualTo("Hold Alt to draw"));
        Click(_under.Middle);
        Eventually(() => (_under.Presses, _under.Releases) == (1, 1), "a click goes through");

        KeyDown(Keys.Menu);
        var middleOfLine = DrawLine();
        KeyUp(Keys.Menu);
        Eventually(() => IsClose(PixelAt(middleOfLine), InkColors.Find("green")!.Fixed!.Value), "the line is on screen");
        _under.CatchUp();
        Assert.That((_under.Presses, _under.Releases), Is.EqualTo((1, 1)), "drawing doesn't go through");
        Assert.That(_under.MenusOpened, Is.Zero, "letting go of Alt doesn't open the app's menu");

        DoubleTapShift();
        Eventually(() => !_app.Overlay.Input.ClickThrough, "a double tap turns clicks into taps");
        Tap(Keys.Escape);
        WaitUntilOff();
        TurnOn();
        Assert.That(_app.Overlay.Input.ClickThrough, "it is the mouse again the next time");
    }

    [Test]
    public void Drawing_with_alt_never_opens_the_apps_menu_even_while_the_drawing_thread_is_busy()
    {
        Settings.Current.HandAsMouse = true;
        TurnOn();
        Click(_under.Middle);
        Eventually(() => _under.Releases == 1, "the app is in front");

        using var free = new ManualResetEventSlim();
        using var done = new ManualResetEventSlim();
        _app.Overlay.Post(() => { free.Wait(1500); done.Set(); }); // less than the watchdog allows
        try
        {
            KeyDown(Keys.Menu);
            Press();
            Release();
            KeyUp(Keys.Menu);
            _under.CatchUp();
            Assert.That(done.IsSet, Is.False, "the drawing thread was busy all along");
            Assert.That(_under.MenusOpened, Is.Zero);
        }
        finally
        {
            free.Set();
            done.Wait(5000);
        }
    }

    [Test]
    public void Switching_the_hand_to_the_mouse_and_back_works_at_once()
    {
        TurnOn();
        OnAppThread(() => Settings.Update(s => s.HandAsMouse = true));
        Eventually(() => _app.Overlay.Input.ClickThrough, "clicks go through");
        OnAppThread(() => Settings.Update(s => s.HandAsMouse = false));
        Eventually(() => !_app.Overlay.Input.ClickThrough, "clicks are taps");
    }

    [Test]
    public void The_reminder_that_clicks_go_through_is_gone_the_next_time()
    {
        TurnOn();
        DoubleTapShift();
        Eventually(() => Toolbar(t => t.HintText) == "Click-through", "the reminder shows once the hint is over");
        Tap(Keys.Escape);
        WaitUntilOff();
        TurnOn();
        Assert.That(Toolbar(t => t.HintText), Is.Null);
    }

    [Test]
    public void Scrolling_reaches_the_app_underneath()
    {
        TurnOn();
        MoveTo(_under.Middle);
        // One at a time: Windows merges notches that arrive together, and now and then loses one, even without TinyHands.
        for (int sent = 1; sent <= 3; sent++)
        {
            Scroll(-1);
            Eventually(() => _under.Scrolled == -sent, $"notch {sent} arrives", seen: () => $"{_under.Scrolled} so far");
        }
    }

    // ---- drawing ----

    [Test]
    public void Dragging_draws_a_line_that_the_app_underneath_never_notices()
    {
        TurnOn();
        var middleOfLine = DrawLine();

        var green = InkColors.Find("green")!.Fixed!.Value;
        Eventually(() => IsClose(PixelAt(middleOfLine), green), "the line is on screen, in the chosen color");
        Assert.That((_under.Presses, _under.Releases), Is.EqualTo((0, 0)));

        Tap(Keys.ControlKey, Keys.Menu, Keys.X);
        Eventually(() => IsClose(PixelAt(middleOfLine), _under.Color), "Ctrl+Alt+X clears it");
    }

    [Test]
    public void Dragging_with_the_right_button_draws_a_rectangle_that_the_app_underneath_never_notices()
    {
        TurnOn();
        MoveTo(_under.At(0.2, 0.2));
        PressRight();
        for (double at = 0.2; at <= 0.6; at += 0.05) MoveTo(_under.At(at, at));
        ReleaseRight();
        MoveTo(_under.At(0.8, 0.8)); // the hand hangs below the cursor, so this uncovers the rectangle

        var green = InkColors.Find("green")!.Fixed!.Value;
        Eventually(() => IsClose(PixelAt(_under.At(0.4, 0.2)), green), "its top edge is on screen, in the chosen color");
        Assert.That(IsClose(PixelAt(_under.At(0.2, 0.4)), green), Is.True, "and its left edge");
        Assert.That(IsClose(PixelAt(_under.At(0.4, 0.4)), _under.Color), Is.True, "and it is empty inside");
        _under.CatchUp();
        Assert.That((_under.Presses, _under.Releases), Is.EqualTo((0, 0)));
    }

    [Test]
    public void Undo_brings_back_a_cleared_line_and_then_takes_it_away()
    {
        TurnOn();
        var middleOfLine = DrawLine();
        var green = InkColors.Find("green")!.Fixed!.Value;
        Eventually(() => IsClose(PixelAt(middleOfLine), green), "the line is on screen");

        Tap(Keys.ControlKey, Keys.Menu, Keys.X);
        Eventually(() => IsClose(PixelAt(middleOfLine), _under.Color), "Ctrl+Alt+X clears it");
        Tap(Keys.ControlKey, Keys.Menu, Keys.Z);
        Eventually(() => IsClose(PixelAt(middleOfLine), green), "Ctrl+Alt+Z brings it back");
        Tap(Keys.ControlKey, Keys.Menu, Keys.Z);
        Eventually(() => IsClose(PixelAt(middleOfLine), _under.Color), "and then takes it away");
    }

    [Test]
    public void The_undo_button_on_the_toolbar_takes_a_line_away()
    {
        TurnOn();
        var middleOfLine = DrawLine();
        Eventually(() => IsClose(PixelAt(middleOfLine), InkColors.Find("green")!.Fixed!.Value), "the line is on screen");

        Click(MiddleOf(Toolbar(t => t.ButtonOnScreen(TinyHands.Toolbar.UndoId))));
        Eventually(() => IsClose(PixelAt(middleOfLine), _under.Color), "the undo button takes it away");
    }

    /// Drags across the window underneath. Returns the middle of the line that should be there now.
    private Point DrawLine()
    {
        var start = _under.At(0.2, 0.2);
        var end = _under.At(0.8, 0.2);
        MoveTo(start);
        Press();
        for (int x = start.X; x < end.X; x += 15) MoveTo(new Point(x, start.Y));
        MoveTo(end);
        Release();
        MoveTo(_under.At(0.5, 0.8)); // the hand hangs below the cursor, so this uncovers the line
        return _under.At(0.5, 0.2);
    }

    // ---- on, off and the cursor ----

    [Test]
    public void The_shortcut_turns_the_pointer_on_and_off_and_esc_turns_it_off()
    {
        Tap(Keys.ControlKey, Keys.Menu, Keys.H);
        WaitUntilOn();
        Tap(Keys.ControlKey, Keys.Menu, Keys.H);
        WaitUntilOff();
        TurnOn();
        Tap(Keys.Escape);
        WaitUntilOff();

        _under.Forget();
        Click(_under.Middle);
        Eventually(() => _under.Presses == 1, "clicks work again");
    }

    [Test]
    public void The_hand_replaces_the_mouse_cursor_except_over_the_toolbar()
    {
        MoveTo(_under.Middle);
        Assert.That(ArrowIsVisible(), Is.True, "before");
        TurnOn();
        Eventually(() => !ArrowIsVisible(), "hidden while the pointer is on");
        MoveTo(MiddleOf(Toolbar(t => t.Bounds)));
        Eventually(ArrowIsVisible, "back over the toolbar");
        MoveTo(_under.Middle);
        Eventually(() => !ArrowIsVisible(), "hidden again");
        Tap(Keys.Escape);
        Eventually(ArrowIsVisible, "back when the pointer is off");
    }

    [Test]
    public void The_hand_is_drawn_and_the_app_underneath_still_shows_and_updates()
    {
        TurnOn();
        MoveTo(_under.Middle);
        var corner = _under.At(0.05, 0.1); // the hand and its stick come from the lower right
        var hand = new Rectangle(_under.Middle.X - 60, _under.Middle.Y, 120, 100);
        Eventually(() => IsClose(PixelAt(corner), _under.Color), "the window shows");
        Eventually(() => Unlike(_under.Color, hand) > 300, "the hand is drawn at the cursor");

        _under.ChangeColor(Color.SteelBlue);
        Eventually(() => IsClose(PixelAt(corner), Color.SteelBlue), "the window's change shows");
    }

    // ---- our own windows ----

    [Test]
    public void The_toolbar_and_its_menu_work_while_the_pointer_is_on()
    {
        TurnOn();
        Click(MiddleOf(Toolbar(t => t.ButtonOnScreen(PointerStyles.LaserId))));
        Eventually(() => _app.Style.IsLaser, "the laser button picks the laser");

        Click(MiddleOf(Toolbar(t => t.ButtonOnScreen(TinyHands.Toolbar.PenId))));
        Eventually(() => Settings.Current.Highlighter, "the pen button picks the highlighter");

        Click(MiddleOf(Toolbar(t => t.ButtonOnScreen(TinyHands.Toolbar.InkId))));
        Eventually(() => Toolbar(t => t.OpenMenu.Visible), "the color menu opens");
        Click(MiddleOf(Toolbar(t => t.OpenMenu.RectangleToScreen(t.OpenMenu.Items.Cast<ToolStripItem>().Single(i => i.Text == "Red").Bounds))));
        Eventually(() => Settings.Current is { InkColor: "red", Highlighter: false }, "a click in the menu picks the color");

        _under.Forget();
        Click(_under.Middle);
        _under.CatchUp();
        Assert.That(_under.Presses, Is.Zero, "clicks are taps again once the menu has closed");
    }

    [Test]
    public void The_toolbar_can_be_hidden_and_shown()
    {
        TurnOn();
        OnAppThread(() => Settings.Update(s => s.ShowToolbar = false));
        Assert.That(Toolbar(t => t.Visible), Is.False);
        OnAppThread(() => Settings.Update(s => s.ShowToolbar = true));
        Assert.That(Toolbar(t => t.Visible), Is.True);
    }

    [Test]
    public void The_settings_window_works_while_the_pointer_is_on()
    {
        OnAppThread(_app.OpenSettings);
        // Over the counting window, so a click that slipped past it would be noticed.
        OnAppThread(() => _app.OpenWindow<SettingsWindow>()!.Location = _under.At(0.1, 0.1));
        TurnOn();
        _under.Forget();

        Click(MiddleOf(InSettings<CheckBox>("Show shadow", c => c.RectangleToScreen(c.ClientRectangle))));
        Eventually(() => !Settings.Current.ShowShadow, "a checkbox works");

        // Make the list reach outside the window, as a long one does near its edge, and pick from that part.
        Click(MiddleOf(InSettings<ComboBox>("Line color", c =>
        {
            c.DropDownWidth = 600;
            return c.RectangleToScreen(c.ClientRectangle);
        })));
        Eventually(() => InSettings<ComboBox>("Line color", c => c.DroppedDown), "the list opens");
        var (list, count) = InSettings<ComboBox>("Line color", c => (OpenListOf(c), c.Items.Count));
        var window = OnAppThread(() => _app.OpenWindow<SettingsWindow>()!.Bounds);
        int red = InkColors.All.ToList().FindIndex(c => c.Id == "red");
        var item = new Point(list.Right - 20, list.Top + (int)((red + 0.5) * list.Height / count));
        Assert.That(window.Contains(item), Is.False, "the list reaches outside the window");
        Click(item);
        Eventually(() => Settings.Current.InkColor == "red", "a click on the list outside the window works");
        _under.CatchUp();
        Assert.That(_under.Presses, Is.Zero, "nothing slipped through");
    }

    [Test]
    public void The_help_window_can_be_closed_with_the_mouse_while_the_pointer_is_on()
    {
        TurnOn();
        OnAppThread(_app.OpenHelp);
        OnAppThread(() => _app.OpenWindow<HelpWindow>()!.Location = _under.At(0.1, 0.1));
        Click(MiddleOf(OnAppThread(() =>
        {
            var ok = _app.OpenWindow<HelpWindow>()!.Controls.Find("OK", searchAllChildren: true).Single();
            return ok.RectangleToScreen(ok.ClientRectangle);
        })));
        Eventually(() => OnAppThread(() => _app.OpenWindow<HelpWindow>() == null), "OK closes it");
        Assert.That(_app.IsOn, Is.True, "and the pointer stays on");
    }

    [Test]
    public void Sharing_one_window_shows_it_with_the_hand_on_it()
    {
        var window = _under.Invoke(() => _under.Handle);
        OnAppThread(() => _app.Share(new OpenWindow((Windows.Win32.Foundation.HWND)window, "the app underneath")));
        TurnOn();
        MoveTo(_under.Middle);
        Eventually(() => OnAppThread(() =>
        {
            var view = Application.OpenForms.OfType<SharedView>().Single();
            using var seen = PictureOf(view);
            var hand = new Rectangle(_under.Middle.X - view.Left - 60, _under.Middle.Y - view.Top, 120, 100);
            return IsClose(seen.GetPixel(seen.Width / 20, seen.Height / 5), _under.Color) && Unlike(_under.Color, seen, hand) > 300;
        }), "the shared window shows the app and the hand");

        OnAppThread(_app.StopSharing);
        Assert.That(OnAppThread(() => _app.SharedWindow), Is.Null);
    }

    [Test]
    public void The_share_button_shares_the_window_in_front()
    {
        var window = new OpenWindow((Windows.Win32.Foundation.HWND)_under.Invoke(() => _under.Handle), "the app underneath");
        TurnOn();
        Toolbar(t => t.WindowInFront = () => window); // it leaves out TinyHands' own windows, and in these tests that includes this one
        Click(MiddleOf(Toolbar(t => t.ButtonOnScreen(TinyHands.Toolbar.ShareId))));
        Eventually(() => OnAppThread(() => _app.SharedWindow) == window, "it is shared");
        Assert.That(Toolbar(t => t.HintText), Is.EqualTo(Messages.NowShareHint.Text));
        OnAppThread(_app.StopSharing);
    }

    // ---- the safety promise ----

    [Test]
    public void If_the_drawing_thread_freezes_the_mouse_and_cursor_come_back() =>
        FreezeAndCheck(freeze => _app.Overlay.Post(freeze));

    [Test]
    public void If_the_ui_thread_freezes_the_mouse_and_cursor_come_back() =>
        FreezeAndCheck(freeze => _app.Invoker.BeginInvoke(freeze));

    private void FreezeAndCheck(Action<Action> onThread)
    {
        TurnOn();
        MoveTo(_under.Middle);
        Eventually(() => !ArrowIsVisible(), "the cursor is hidden");
        using var thaw = new ManualResetEventSlim();
        using var thawed = new ManualResetEventSlim();
        onThread(() =>
        {
            thaw.Wait(20000);
            thawed.Set();
        });
        try
        {
            Eventually(() => !_app.IsOn && !_app.Overlay.Input.IsInstalled, "the watchdog turned the pointer off", 8000);
            Assert.That(thawed.IsSet, Is.False, "still frozen");
            Eventually(ArrowIsVisible, "the cursor is back");
            _under.Forget();
            Click(_under.Middle);
            Eventually(() => _under.Presses == 1, "clicks work");
            Assert.That(thawed.IsSet, Is.False, "all while still frozen");
        }
        finally
        {
            thaw.Set();
            thawed.Wait(5000);
        }
        TurnOn(); // it recovers, and can be used again
    }

    // ---- helpers ----

    private void TurnOn()
    {
        OnAppThread(() => _app.Overlay.Activate());
        WaitUntilOn();
    }

    private void WaitUntilOn() =>
        Eventually(() => _app.IsOn && _app.Overlay.Input.IsInstalled && Toolbar(t => t.Visible), "the pointer is on");

    private void WaitUntilOff() =>
        Eventually(() => !_app.IsOn && !_app.Overlay.Input.IsInstalled && !Toolbar(t => t.Visible), "the pointer is off");

    private static void DoubleTapShift()
    {
        Tap(Keys.ShiftKey);
        Tap(Keys.ShiftKey);
    }

    private void OnAppThread(Action action) => _app.Invoker.Invoke(action);
    private T OnAppThread<T>(Func<T> read) => _app.Invoker.Invoke(read);
    private T Toolbar<T>(Func<Toolbar, T> read) => OnAppThread(() => read(_app.Toolbar));
    private TResult InSettings<TControl, TResult>(string name, Func<TControl, TResult> read) where TControl : Control =>
        OnAppThread(() => read((TControl)_app.OpenWindow<SettingsWindow>()!.Controls.Find(name, searchAllChildren: true).Single()));
    private Rectangle InSettings<TControl>(string name, Func<TControl, Rectangle> read) where TControl : Control => InSettings<TControl, Rectangle>(name, read);
    private bool InSettings<TControl>(string name, Func<TControl, bool> read) where TControl : Control => InSettings<TControl, bool>(name, read);
    private (Rectangle, int) InSettings<TControl>(string name, Func<TControl, (Rectangle, int)> read) where TControl : Control => InSettings<TControl, (Rectangle, int)>(name, read);

    private static Point MiddleOf(Rectangle r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    /// Only on GitHub, where nobody was watching. On your own PC it would save a picture of your screen.
    private static void KeepPictureOfFailure()
    {
        var test = TestContext.CurrentContext;
        if (test.Result.Outcome.Status != NUnit.Framework.Interfaces.TestStatus.Failed || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        var path = Path.Combine(test.WorkDirectory, $"{test.Test.MethodName}.png");
        using var picture = Capture(SystemInformation.VirtualScreen);
        picture.Save(path);
        TestContext.AddTestAttachment(path);
    }

    /// The app underneath: a plain window on a thread of its own that counts what reaches it.
    private sealed class AppUnderneath : Form
    {
        private readonly Thread _thread;
        private volatile int _presses, _releases, _scrolled, _menusOpened;
        private volatile object _lastMove = Point.Empty;
        private Rectangle _area;

        public AppUnderneath()
        {
            Text = "TinyHands end-to-end tests: please don't touch the mouse";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.White;
            var screen = Screen.PrimaryScreen!.WorkingArea;
            _area = new Rectangle(screen.X + screen.Width / 2 - 300, screen.Y + 60, 600, 400); // above the toolbar, even at 1024x768
            Bounds = _area;
            using var shown = new ManualResetEventSlim();
            Shown += (_, _) => shown.Set();
            _thread = new Thread(() => Application.Run(this)) { IsBackground = true, Name = "App underneath" };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            if (!shown.Wait(10000)) throw new TimeoutException("The window underneath did not open.");
        }

        public int Presses => _presses;
        public int Releases => _releases;
        public int Scrolled => _scrolled;
        public int MenusOpened => _menusOpened;

        public Point Middle => At(0.5, 0.5);
        public Point At(double x, double y) => new(_area.X + (int)(_area.Width * x), _area.Y + (int)(_area.Height * y));

        public Color Color => BackColor;
        public void ChangeColor(Color color) => Invoke(() => BackColor = color);

        public void Forget()
        {
            CatchUp();
            _presses = _releases = _scrolled = _menusOpened = 0;
        }

        /// Waits until everything sent so far has arrived: input keeps its order, so once a mouse move gets
        /// here, any click sent before it has too. That is how a test can say that a click did not arrive.
        public void CatchUp()
        {
            var marker = At(0.02, _lastMove.Equals(At(0.02, 0.9)) ? 0.95 : 0.9);
            MoveTo(marker);
            Eventually(() => _lastMove.Equals(marker), "the window underneath has seen the mouse move");
        }

        protected override void WndProc(ref Message m)
        {
            const int mouseMove = 0x200, leftDown = 0x201, leftUp = 0x202, leftAgain = 0x203, rightDown = 0x204, rightUp = 0x205, rightAgain = 0x206, wheel = 0x20A, sysCommand = 0x112, keyMenu = 0xF100;
            switch (m.Msg)
            {
                case sysCommand when ((int)m.WParam & 0xFFF0) == keyMenu: Interlocked.Increment(ref _menusOpened); return; // but don't open it: it would get in the way
                case mouseMove: _lastMove = PointToScreen(new Point((short)(m.LParam & 0xFFFF), (short)((m.LParam >> 16) & 0xFFFF))); break;
                // The "again" ones replace the press when it is the second of a double-click.
                case leftDown or rightDown or leftAgain or rightAgain: Interlocked.Increment(ref _presses); break;
                case leftUp or rightUp: Interlocked.Increment(ref _releases); break;
                case wheel: Interlocked.Add(ref _scrolled, (short)((m.WParam >> 16) & 0xFFFF) / 120); break;
            }
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && InvokeRequired)
            {
                Invoke(Close); // ends its message loop, which disposes it on its own thread
                _thread.Join(5000);
                return;
            }
            base.Dispose(disposing);
        }
    }
}
