namespace TinyHands.Tests;

public class ShutdownTests
{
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
