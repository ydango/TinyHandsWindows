namespace TinyHands.Tests;

public class WatchdogTests
{
    [Test]
    public void Does_nothing_while_the_pointer_is_off()
    {
        Assert.That(Watchdog.Check(active: false, renderAgeMs: 999_999, uiAgeMs: 999_999), Is.Null);
    }

    [Test]
    public void Healthy_threads_are_left_alone()
    {
        Assert.That(Watchdog.Check(true, Watchdog.RenderStallMs, Watchdog.UiStallMs), Is.Null);
    }

    [Test]
    public void Trips_when_the_render_thread_stalls()
    {
        Assert.That(Watchdog.Check(true, Watchdog.RenderStallMs + 1, 0), Does.Contain("render thread"));
    }

    [Test]
    public void Trips_when_the_ui_thread_stalls()
    {
        Assert.That(Watchdog.Check(true, 0, Watchdog.UiStallMs + 1), Does.Contain("UI thread"));
    }

    [Test]
    public void Render_stall_is_reported_first_when_both_stall()
    {
        Assert.That(Watchdog.Check(true, 10_000, 10_000), Does.Contain("render thread"));
    }
}
