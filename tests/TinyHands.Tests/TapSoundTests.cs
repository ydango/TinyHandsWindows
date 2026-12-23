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

    [Test]
    public void Every_shipped_sound_can_be_played_and_heard()
    {
        var folder = Path.Combine(PointerStyles.AssetsDirectory, "sounds");
        if (!Directory.Exists(folder)) Assert.Ignore("sounds not fetched; run scripts/fetch-assets.ps1");
        Assert.That(TapSound.Available.Count(), Is.EqualTo(15));
        Assert.Multiple(() =>
        {
            foreach (var (id, _) in TapSound.Available)
            {
                var wav = File.ReadAllBytes(Path.Combine(folder, $"tap_{id}.wav"));
                var format = Part(wav, "fmt ");
                var sound = Part(wav, "data");
                Assert.That(BinaryPrimitives.ReadInt16LittleEndian(format), Is.EqualTo(1), $"{id}: PCM");
                Assert.That(BinaryPrimitives.ReadInt16LittleEndian(format[14..]), Is.EqualTo(16), $"{id}: bits per sample");
                Assert.That(sound.Length / (double)BinaryPrimitives.ReadInt32LittleEndian(format[8..]), Is.InRange(0.01, 1), $"{id}: seconds");
                int loudest = 0;
                for (int i = 0; i + 1 < sound.Length; i += 2) loudest = Math.Max(loudest, Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(sound[i..])));
                Assert.That(loudest, Is.GreaterThan(2000), $"{id}: loud enough to hear");
            }
        });
    }

    /// One part of a .wav file, by its four-letter name. Empty if there is none.
    private static ReadOnlySpan<byte> Part(ReadOnlySpan<byte> wav, string name)
    {
        for (int at = 12; at + 8 <= wav.Length;)
        {
            int length = BinaryPrimitives.ReadInt32LittleEndian(wav[(at + 4)..]);
            if (Encoding.ASCII.GetString(wav.Slice(at, 4)) == name) return wav.Slice(at + 8, length);
            at += 8 + length + length % 2;
        }
        return [];
    }
}
