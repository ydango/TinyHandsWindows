using System.Buffers.Binary;
using System.Text;

namespace TinyHands.Tests;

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
