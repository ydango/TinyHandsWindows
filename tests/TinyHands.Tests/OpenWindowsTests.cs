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

    [Test]
    public void Every_listed_window_has_a_title() =>
        Assert.That(OpenWindows.List().Select(w => w.Title), Has.All.Not.Empty);
}
