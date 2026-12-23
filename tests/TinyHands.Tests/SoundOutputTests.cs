namespace TinyHands.Tests;

public class SoundOutputTests
{
    [TearDown]
    public void LetItSleep() => SoundOutput.Close();

    [TestCase(true, 0, true)]
    [TestCase(true, 60_000, true, Description = "a presenter who stops to talk")]
    [TestCase(true, Tuning.SoundSleepsAfterMs, false, Description = "or the PC could never go to sleep")]
    [TestCase(false, 0, false, Description = "the tap sound is off")]
    public void Stays_awake_while_a_tap_may_be_heard(bool soundOn, long mouseStillForMs, bool awake)
    {
        Assert.That(SoundOutput.ShouldBeAwake(soundOn, mouseStillForMs), Is.EqualTo(awake));
    }

    [Test]
    public void What_keeps_it_awake_is_too_faint_to_hear_but_not_silence()
    {
        var samples = SoundOutput.Inaudible();
        Assert.That(samples, Is.All.InRange(-1, 1).And.All.Not.Zero);
        Assert.That(samples.Sum(s => s), Is.Zero, "as much up as down, so that it repeats without a click");
    }

    [Test]
    public void Can_be_woken_and_let_go_again_and_again()
    {
        SoundOutput.Open();
        if (!SoundOutput.IsAwake) Assert.Ignore("this PC has no sound output");
        SoundOutput.Open(); // already awake
        Assert.That(SoundOutput.IsAwake);
        SoundOutput.Close();
        Assert.That(SoundOutput.IsAwake, Is.False);
        SoundOutput.Close(); // already asleep
        SoundOutput.Open();
        Assert.That(SoundOutput.IsAwake);
    }

    [Test]
    public void Follows_what_was_asked_last()
    {
        SoundOutput.Open();
        if (!SoundOutput.IsAwake) Assert.Ignore("this PC has no sound output");
        SoundOutput.Close();
        TapSound.Muted = false; // nothing here plays a tap
        try
        {
            foreach (bool on in new[] { true, false, true }) SoundOutput.KeepAwake(on);
            Assert.That(() => SoundOutput.IsAwake, Is.True.After(5000, 20));
            SoundOutput.KeepAwake(false);
            Assert.That(() => SoundOutput.IsAwake, Is.False.After(5000, 20));
        }
        finally
        {
            SoundOutput.KeepAwake(false);
            TapSound.Muted = true;
        }
    }
}
