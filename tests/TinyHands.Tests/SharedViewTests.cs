using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TinyHands.Tests;

/// Shares windows of its own, next to the screens where nobody sees them, or beneath everything else.
[Apartment(ApartmentState.STA)]
public class SharedViewTests
{
    private static Point Outside => new(SystemInformation.VirtualScreen.Right + 500, 200);
    private readonly List<Form> _open = [];
    private readonly List<OverlayWindow> _overlay = [];
    private SharedView? _view;
    private int _closedByTarget;

    [SetUp]
    public void Start() => (_view, _closedByTarget) = (null, 0);

    [TearDown]
    public void CloseAll()
    {
        _view?.Dispose();
        foreach (var form in _open) form.Dispose();
        _open.Clear();
        _overlay.Clear();
    }

    [TestCase(FormBorderStyle.None)]
    [TestCase(FormBorderStyle.Sizable)] // has an invisible edge
    [TestCase(FormBorderStyle.Fixed3D)] // has a wider one
    public void Shows_the_window_exactly_with_the_hand_on_it(FormBorderStyle border)
    {
        var target = OpenOnScreen(Color.Blue, border); // Windows doesn't paint windows outside the screens
        var mark = new Panel { BackColor = Color.Lime, Bounds = new Rectangle(40, 60, 9, 9) };
        target.Controls.Add(mark);
        var hand = OpenOnScreen(Color.Red, FormBorderStyle.None);
        hand.Bounds = new Rectangle(target.Left + 200, target.Top + 150, 30, 20);
        Share(target);
        _overlay.Add(new OverlayWindow((HWND)hand.Handle, hand.Bounds));
        _view!.OverlayChanged();

        var markAt = mark.PointToScreen(Point.Empty) - (Size)_view.Location;
        var handAt = hand.Location - (Size)_view.Location;
        Eventually(() =>
        {
            using var seen = Picture();
            return IsAt(seen, new Rectangle(markAt, mark.Size), Color.Lime, Color.Blue) && IsAt(seen, new Rectangle(handAt, hand.Size), Color.Red, Color.Blue);
        }, "both are where they are on the real window, to the pixel");

        _overlay.Clear();
        _view.OverlayChanged();
        Eventually(() =>
        {
            using var seen = Picture();
            return Same(seen.GetPixel(handAt.X + 5, handAt.Y + 5), Color.Blue);
        }, "the hand is gone when the pointer is off");
    }

    [Test]
    public void The_hand_is_still_on_top_after_switching_to_another_window()
    {
        var first = OpenOnScreen(Color.Blue, FormBorderStyle.None);
        var second = OpenOnScreen(Color.Green, FormBorderStyle.None);
        var hand = OpenOnScreen(Color.Red, FormBorderStyle.None);
        hand.Bounds = new Rectangle(first.Left + 200, first.Top + 150, 30, 20);
        _overlay.Add(new OverlayWindow((HWND)hand.Handle, hand.Bounds));
        Share(first);
        _view!.SwitchTo(Window(second));
        Eventually(() =>
        {
            using var seen = Picture();
            return IsAt(seen, new Rectangle(200, 150, 30, 20), Color.Red, Color.Green);
        }, "the second window shows, with the hand on it");
    }

    [Test]
    public void Notices_when_only_the_invisible_edge_changes()
    {
        var target = OpenOnScreen(Color.Blue, FormBorderStyle.Sizable);
        var mark = new Panel { BackColor = Color.Lime, Bounds = new Rectangle(40, 60, 9, 9) };
        target.Controls.Add(mark);
        Share(target);
        var (frame, before) = (SharedView.FrameOf((HWND)target.Handle), target.Bounds);

        target.FormBorderStyle = FormBorderStyle.Fixed3D;
        var now = SharedView.FrameOf((HWND)target.Handle);
        target.Bounds = Rectangle.FromLTRB(target.Left + frame.Left - now.Left, target.Top + frame.Top - now.Top,
            target.Right + frame.Right - now.Right, target.Bottom + frame.Bottom - now.Bottom);
        Assert.That(SharedView.FrameOf((HWND)target.Handle), Is.EqualTo(frame));
        Assert.That(target.Bounds, Is.Not.EqualTo(before), "only the edge changed");

        _view!.Follow();
        var markAt = mark.PointToScreen(Point.Empty) - (Size)_view.Location;
        Eventually(() =>
        {
            using var seen = Picture();
            return IsAt(seen, new Rectangle(markAt, mark.Size), Color.Lime, Color.Blue);
        }, "the picture still lines up");
    }

    [Test]
    public void Stays_right_behind_the_window_as_it_moves_and_changes_size()
    {
        var target = Open(Color.Blue);
        Share(target);
        AssertBehind(target);
        target.Bounds = new Rectangle(target.Left + 70, target.Top + 30, 500, 350);
        _view!.Follow();
        AssertBehind(target);
        PInvoke.SetWindowPos((HWND)_view.Handle, default(HWND) /* the top */, 0, 0, 0, 0,
            SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
        _view.Follow();
        AssertBehind(target);
    }

    [Test]
    public void Waits_next_to_the_screens_while_the_window_is_minimized()
    {
        var target = Open(Color.Blue);
        Share(target);
        PInvoke.ShowWindow((HWND)target.Handle, SHOW_WINDOW_CMD.SW_SHOWMINNOACTIVE);
        _view!.Follow();
        Assert.That(SystemInformation.VirtualScreen.IntersectsWith(_view.Bounds), Is.False);
        Assert.That(_view.WindowState, Is.EqualTo(FormWindowState.Normal), "or the call would show nothing");
        PInvoke.ShowWindow((HWND)target.Handle, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
        _view.Follow();
        AssertBehind(target);
    }

    [Test]
    public void Goes_back_to_the_window_before_when_one_closes_and_closes_with_the_last()
    {
        var slides = Open(Color.Blue);
        var slideShow = Open(Color.Green);
        Share(slides);
        _view!.SwitchTo(Window(slideShow));
        AssertBehind(slideShow);

        slideShow.Close();
        _view.Follow();
        AssertBehind(slides);
        Assert.That(_closedByTarget, Is.Zero);

        slides.Close();
        _view.Follow();
        Assert.That(_view.IsDisposed, Is.True);
        Assert.That(_closedByTarget, Is.EqualTo(1));
    }

    [TestCase(120, 120, 1020, 720, 886, 593, 7, 0, TestName = "An ordinary window")]
    [TestCase(-8, -8, 3848, 2120, 3840, 2112, 8, 8, TestName = "A maximized window")]
    [TestCase(120, 120, 1020, 720, 443, 297, 4, 0, TestName = "An old app that Windows enlarges to 200%")]
    public void Leaves_out_the_invisible_edge(int left, int top, int right, int bottom, int width, int height, int x, int y)
    {
        var window = Rectangle.FromLTRB(left, top, right, bottom);
        var frame = Rectangle.FromLTRB(left + (left < 0 ? 8 : 7), top + (top < 0 ? 8 : 0), right - (left < 0 ? 8 : 7), bottom - (left < 0 ? 8 : 7));
        Assert.That(SharedView.PartInFrame(window, frame, new Size(width, height)), Is.EqualTo(new Rectangle(x, y, width, height)));
    }

    // ---- helpers ----

    private QuietWindow Open(Color color, FormBorderStyle border = FormBorderStyle.Sizable)
    {
        var form = new QuietWindow { BackColor = color, FormBorderStyle = border, Bounds = new Rectangle(Outside, new Size(400, 300)) };
        _open.Add(form);
        form.Show();
        return form;
    }

    private QuietWindow OpenOnScreen(Color color, FormBorderStyle border)
    {
        var form = Open(color, border);
        PInvoke.SetWindowPos((HWND)form.Handle, new HWND(1) /* the bottom */, 100, 100, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
        return form;
    }

    private static OpenWindow Window(Form form) => new((HWND)form.Handle, form.Text);

    private void Share(Form target)
    {
        _view = new SharedView(Window(target), () => _overlay);
        _view.TargetClosed += () => _closedByTarget++;
        _view.Show();
    }

    private void AssertBehind(Form target)
    {
        Assert.That(_view!.Bounds, Is.EqualTo(SharedView.FrameOf((HWND)target.Handle)));
        var next = (HWND)target.Handle;
        do next = PInvoke.GetWindow(next, GET_WINDOW_CMD.GW_HWNDNEXT); while (!next.IsNull && !PInvoke.IsWindowVisible(next));
        Assert.That((IntPtr)next, Is.EqualTo(_view.Handle));
    }

    /// Whether exactly this area has this colour, with the other one around it.
    private static bool IsAt(Bitmap picture, Rectangle area, Color color, Color around) =>
        Same(picture.GetPixel(area.Left, area.Top), color) && Same(picture.GetPixel(area.Right - 1, area.Bottom - 1), color)
        && Same(picture.GetPixel(area.Left - 1, area.Top - 1), around) && Same(picture.GetPixel(area.Right, area.Bottom), around);

    private static bool Same(Color a, Color b) => a.ToArgb() == b.ToArgb();

    private Bitmap Picture() => Desktop.PictureOf(_view!);

    private static void Eventually(Func<bool> check, string what) => Desktop.Eventually(() =>
    {
        Application.DoEvents(); // the windows are on this thread
        return check();
    }, what);

    /// Never takes the focus.
    private sealed class QuietWindow : Form
    {
        public QuietWindow() => (StartPosition, ShowInTaskbar) = (FormStartPosition.Manual, false);
        protected override bool ShowWithoutActivation => true;
    }
}
