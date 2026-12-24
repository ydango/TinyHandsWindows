using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TinyHands.Tests;

public class OpenWindowsTests
{
    private const uint AppWindow = 0x40000, ToolWindow = 0x80, NoActivate = 0x08000000;

    [TestCase(0u, false, true, TestName = "An app's window")]
    [TestCase(0u, true, false, TestName = "A dialog that belongs to one")]
    [TestCase(ToolWindow, false, false, TestName = "A palette or an overlay")]
    [TestCase(NoActivate, false, false, TestName = "A window that never gets the keyboard")]
    [TestCase(AppWindow, true, true, TestName = "A dialog with its own taskbar button")]
    public void Lists_what_is_on_the_taskbar(uint style, bool owned, bool expected) =>
        Assert.That(OpenWindows.IsAppWindow((WINDOW_EX_STYLE)style, owned), Is.EqualTo(expected));

    /// Each window is a name, then where it is and what it is like; the one in front comes first.
    [TestCase("back,here front,here,active", "front", TestName = "The active window")]
    [TestCase("front,here back,here", "front", TestName = "The one in front if none here is active")]
    [TestCase("other,active front,here", "front", TestName = "One on this monitor rather than the active one elsewhere")]
    [TestCase("panel,here,floats front,here", "front", TestName = "Not a call's panel that floats in front")]
    [TestCase("show,here,floats,active front,here", "show", TestName = "A slide show, which floats but is active")]
    [TestCase("other mail,active", "mail", TestName = "The active window if there are none on this monitor")]
    [TestCase("", null, TestName = "Nothing without windows")]
    public void Shares_the_window_the_user_means(string windows, string? expected)
    {
        var candidates = windows.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.Split(',')).Select((w, i) =>
            new OpenWindows.Candidate(new OpenWindow((HWND)(nint)(i + 1), w[0]), IsHere: w.Contains("here"), IsActive: w.Contains("active"), Floats: w.Contains("floats")));
        Assert.That(OpenWindows.Choose(candidates)?.Title, Is.EqualTo(expected));
    }

    [Test]
    public void The_window_in_front_is_one_of_the_listed_ones()
    {
        var front = OpenWindows.InFront(default);
        if (front == null) Assert.Ignore("no windows on this desktop");
        Assert.That(OpenWindows.List().Select(w => w.Hwnd), Does.Contain(front!.Hwnd));
    }

    [Test]
    public void Every_listed_window_has_a_title() =>
        Assert.That(OpenWindows.List().Select(w => w.Title), Has.All.Not.Empty);
}
