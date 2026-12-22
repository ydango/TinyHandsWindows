using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Media.Audio;

namespace TinyHands;

/// Plays the little tap sound. Uses the TinyHands .wav files if they were fetched into
/// assets\sounds, otherwise a synthesized "thock".
internal static class TapSound
{
    /// The one that always works: synthesized when the sound files weren't fetched.
    public const string DefaultId = "thock";

    private static readonly (string id, string title)[] Choices =
    {
        ("thock", "Thock"), ("click", "Click"), ("tock", "Tock"), ("clack", "Clack"),
        ("typewriter", "Typewriter"), ("snap", "Snap"), ("wood", "Wood block"), ("pop", "Pop"),
        ("boop", "Boop"), ("blip", "Blip"), ("coin", "Coin"), ("pew", "Pew"),
        ("squeak", "Squeak"), ("quack", "Quack"), ("chirp", "Chirp"),
    };

    private static readonly object Gate = new();
    private static string? _loaded;
    private static GCHandle _pin;

    public static IEnumerable<(string id, string title)> Available =>
        Choices.Where(c => File.Exists(PathFor(c.id)) || c.id == DefaultId);

    /// Whether a sound in the settings is one of ours. The id becomes part of a file name, and Windows can crash
    /// on a damaged .wav file, so no other id may be used.
    public static bool IsKnown(string? id) => Choices.Any(c => c.id == id);

    private static string PathFor(string id) => Path.Combine(PointerStyles.AssetsDirectory, "sounds", $"tap_{id}.wav");

    /// Only the tests change it, so that they run silently.
    internal static bool Muted { get; set; }

    /// Switches to a sound, and plays it so the user hears what they chose.
    public static void Choose(string id)
    {
        Settings.Update(s => s.TapSound = id);
        Play();
    }

    public static void Play()
    {
        if (Muted) return;
        lock (Gate)
        {
            var choice = Settings.Current.TapSound;
            if (_loaded != choice || !_pin.IsAllocated)
            {
                byte[] wav;
                try
                {
                    var path = PathFor(choice);
                    wav = File.Exists(path) ? File.ReadAllBytes(path) : Synth();
                }
                catch
                {
                    wav = Synth();
                }
                // PlaySound reads the buffer while it plays; stop it before freeing the old one.
                PInvoke.PlaySound(default(PCWSTR), default, 0);
                if (_pin.IsAllocated) _pin.Free();
                _pin = GCHandle.Alloc(wav, GCHandleType.Pinned);
                _loaded = choice;
            }
            unsafe
            {
                // With SND_MEMORY the "name" is a pointer to the whole .wav file in memory.
                PInvoke.PlaySound(new PCWSTR((char*)_pin.AddrOfPinnedObject()), default, SND_FLAGS.SND_ASYNC | SND_FLAGS.SND_MEMORY | SND_FLAGS.SND_NODEFAULT);
            }
        }
    }

    /// A soft wooden "thock": a low decaying tone with a short noisy click on top.
    internal static byte[] Synth()
    {
        const int rate = 44100;
        int n = rate * 70 / 1000;
        var samples = new short[n];
        var rng = new Random(7);
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)rate;
            double body = Math.Sin(2 * Math.PI * 190 * t) * Math.Exp(-t * 70);
            double click = (rng.NextDouble() * 2 - 1) * Math.Exp(-t * 900) * 0.6;
            double overtone = Math.Sin(2 * Math.PI * 520 * t) * Math.Exp(-t * 160) * 0.3;
            samples[i] = (short)Math.Clamp((body + click + overtone) * 0.45 * short.MaxValue, short.MinValue, short.MaxValue);
        }
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        int dataLen = n * 2;
        w.Write("RIFF"u8.ToArray()); w.Write(36 + dataLen); w.Write("WAVE"u8.ToArray());
        w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8.ToArray()); w.Write(dataLen);
        foreach (var s in samples) w.Write(s);
        w.Flush();
        return ms.ToArray();
    }
}
