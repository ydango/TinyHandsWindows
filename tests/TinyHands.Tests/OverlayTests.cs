namespace TinyHands.Tests;

public class OverlayTests
{
    [Test]
    public void Clicks_on_our_own_windows_go_through()
    {
        TestSetup.Reset();
        using var overlay = new Overlay(new SynchronizationContext());
        overlay.Start();
        using var done = new ManualResetEventSlim();
        overlay.SetOwnWindows([new(100, 100, 50, 50), new(400, 100, 50, 50)]);
        overlay.Post(done.Set);
        Assert.That(done.Wait(5000), Is.True);

        Assert.That(overlay.Input.IsOverPassThrough(120, 120), Is.True, "the first window");
        Assert.That(overlay.Input.IsOverPassThrough(420, 120), Is.True, "the second");
        Assert.That(overlay.Input.IsOverPassThrough(300, 120), Is.False, "between them");
        overlay.Shutdown();
    }

    /// The input hook runs on its own thread, so it can still report a click while TinyHands quits.
    [Test]
    public void Input_that_arrives_after_shutdown_does_no_harm()
    {
        TestSetup.Reset();
        using var overlay = new Overlay(new SynchronizationContext());
        overlay.Start(); // never turned on, so nothing is hooked or shown
        using var ran = new ManualResetEventSlim();
        overlay.Post(ran.Set);
        Assert.That(ran.Wait(5000), Is.True, "the drawing thread runs what it is given");

        overlay.Shutdown();

        ran.Reset();
        Assert.That(() => overlay.Post(ran.Set), Throws.Nothing);
        Assert.That(ran.Wait(200), Is.False, "the drawing thread has ended");
    }
}
