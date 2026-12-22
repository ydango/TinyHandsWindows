using Windows.Win32.UI.WindowsAndMessaging;

namespace TinyHands.Tests;

/// The numbers are what Windows 11 reported for these windows.
public class SystemPopupsTests
{
    private static bool Blocks(uint band, Rectangle rect, uint style = 0x00200008) =>
        SystemPopups.BlocksPointer(band, (WINDOW_EX_STYLE)style, rect);

    [TestCase(13, 45, 1222, 858, 938, TestName = "Search takes clicks")]
    [TestCase(6, 0, 0, 3840, 2112, TestName = "Start takes clicks")]
    [TestCase(4, 3480, 0, 360, 2112, TestName = "Notifications take clicks")]
    [TestCase(4, 3456, 0, 384, 2112, TestName = "Quick settings takes clicks")]
    public void An_open_system_popup_takes_clicks(int band, int x, int y, int w, int h) =>
        Assert.That(Blocks((uint)band, new Rectangle(x, y, w, h)), Is.True);

    [Test]
    public void App_windows_do_not_even_when_always_on_top() =>
        Assert.That(Blocks(1, new Rectangle(0, 0, 1920, 1080)), Is.False);

    [Test]
    public void Accessibility_overlays_do_not() =>
        Assert.That(Blocks(2, new Rectangle(0, 0, 3840, 2160)), Is.False);

    [TestCase(0, 0)]
    [TestCase(1, 1)]
    public void Empty_placeholders_do_not(int w, int h) =>
        Assert.That(Blocks(12, new Rectangle(3840, -1683, w, h)), Is.False);

    [Test]
    public void Windows_that_let_clicks_through_do_not() =>
        Assert.That(Blocks(7, new Rectangle(0, 0, 3840, 2160), style: 0x082000A8), Is.False);
}
