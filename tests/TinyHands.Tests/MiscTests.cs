using System.Buffers.Binary;
using System.Text;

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

public class TapSoundTests
{
    [Test]
    public void The_built_in_thock_is_a_valid_short_wav()
    {
        var wav = TapSound.Synth();
        Assert.That(Encoding.ASCII.GetString(wav, 0, 4), Is.EqualTo("RIFF"));
        Assert.That(Encoding.ASCII.GetString(wav, 8, 4), Is.EqualTo("WAVE"));
        Assert.That(BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(4)), Is.EqualTo(wav.Length - 8));
        Assert.That(BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(20)), Is.EqualTo(1), "PCM");
        int rate = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24));
        int bytesPerSec = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(28));
        Assert.That(rate, Is.EqualTo(44100));
        Assert.That((wav.Length - 44) / (double)bytesPerSec, Is.InRange(0.02, 0.5), "seconds");
    }

    [Test]
    public void The_thock_is_not_silent_and_does_not_clip()
    {
        var wav = TapSound.Synth();
        var samples = Enumerable.Range(0, (wav.Length - 44) / 2)
            .Select(i => (int)BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(44 + i * 2))).ToArray();
        Assert.That(samples.Max(Math.Abs), Is.InRange(2000, 32767));
        Assert.That(samples.Count(s => Math.Abs(s) >= 32767), Is.LessThan(5));
    }
}

/// Drives real overlay windows on this PC's monitors with a simulated cursor. It briefly shows
/// a hand on screen, so it only runs when TINYHANDS_DESKTOP_TESTS=1 and there are two monitors.
[Category("Desktop")]
public class MultiMonitorTests
{
    [Test]
    public void Ink_stays_on_its_own_monitor_and_clear_removes_it_everywhere()
    {
        TestSetup.RequireDesktop();
        TestSetup.Reset();
        var log = Overlay.MultiMonitorTest();
        Assert.That(log, Does.Contain("PASS ink stayed on A while the pointer is on B"));
        Assert.That(log, Does.Contain("PASS clear removed ink everywhere"));
        Assert.That(log, Has.None.StartsWith("FAIL"));
    }
}
