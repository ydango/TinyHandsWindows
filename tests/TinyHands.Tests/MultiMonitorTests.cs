namespace TinyHands.Tests;

/// Drives real overlay windows on this PC's monitors with a simulated cursor. It briefly shows
/// a hand on screen, so it only runs when TINYHANDS_DESKTOP_TESTS=1 and there are two monitors.
[Category("Desktop")]
public class MultiMonitorTests
{
    [Test]
    public void Ink_stays_on_its_own_monitor_and_clear_and_undo_work_everywhere()
    {
        TestSetup.RequireDesktop();
        TestSetup.Reset();
        var log = Overlay.MultiMonitorTest();
        Assert.That(log, Does.Contain("PASS ink stayed on A while the pointer is on B"));
        Assert.That(log, Does.Contain("PASS clear removed ink everywhere"));
        Assert.That(log, Does.Contain("PASS undo brought back the ink on both monitors"));
        Assert.That(log, Does.Contain("PASS undo took the lines away, newest first"));
        Assert.That(log, Has.None.StartsWith("FAIL"));
    }
}
