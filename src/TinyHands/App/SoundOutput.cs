using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Media.Audio;

namespace TinyHands;

/// Keeps the PC's sound output awake while taps may be heard. When nothing plays, many outputs go to sleep, external
/// ones above all, and waking up takes longer than a short tap sound lasts: the first tap would be lost.
/// It does so by playing a sound far too faint to hear.
internal static class SoundOutput
{
    private const int Rate = 44100;

    private static readonly object Gate = new();
    private static volatile bool _wanted;
    private static HWAVEOUT _output;
    private static unsafe WAVEHDR* _playing; // followed in memory by its samples, which Windows reads while they play

    internal static bool IsAwake
    {
        get { lock (Gate) return !_output.IsNull; }
    }

    /// Whether to stay awake now. Not after the mouse has been still for long, because Windows
    /// doesn't let a PC go to sleep while a sound plays.
    public static bool ShouldBeAwake(bool soundOn, long mouseStillForMs) => soundOn && mouseStillForMs < Tuning.SoundSleepsAfterMs;

    /// Quick enough to call for every frame: only a change does anything, and that happens on another thread.
    public static void KeepAwake(bool wanted)
    {
        if (_wanted == wanted || TapSound.Muted) return;
        _wanted = wanted;
        ThreadPool.QueueUserWorkItem(_ => CatchUp());
    }

    /// Opens or closes the output, whichever is wanted by now.
    private static void CatchUp()
    {
        lock (Gate)
        {
            if (_wanted && _output.IsNull) Open();
            else if (!_wanted) Close();
        }
    }

    /// Does nothing if there is no sound output.
    internal static unsafe void Open()
    {
        lock (Gate)
        {
            if (!_output.IsNull) return;
            var format = new WAVEFORMATEX
            {
                wFormatTag = (ushort)PInvoke.WAVE_FORMAT_PCM,
                nChannels = 1,
                nSamplesPerSec = Rate,
                nAvgBytesPerSec = Rate * sizeof(short),
                nBlockAlign = sizeof(short),
                wBitsPerSample = 16,
            };
            HWAVEOUT output;
            uint error = PInvoke.waveOutOpen(&output, PInvoke.WAVE_MAPPER, &format, 0, 0, MIDI_WAVE_OPEN_TYPE.CALLBACK_NULL);
            if (error != 0)
            {
                Log.Write($"no sound output to keep awake: error {error}");
                return;
            }
            _output = output;

            var samples = Inaudible();
            _playing = (WAVEHDR*)NativeMemory.AllocZeroed((nuint)(sizeof(WAVEHDR) + samples.Length * sizeof(short)));
            samples.CopyTo(new Span<short>(_playing + 1, samples.Length));
            _playing->lpData = new((byte*)(_playing + 1));
            _playing->dwBufferLength = (uint)(samples.Length * sizeof(short));
            error = PInvoke.waveOutPrepareHeader(_output, _playing, (uint)sizeof(WAVEHDR));
            if (error == 0)
            {
                _playing->dwFlags |= PInvoke.WHDR_BEGINLOOP | PInvoke.WHDR_ENDLOOP;
                _playing->dwLoops = uint.MaxValue; // over a hundred years
                error = PInvoke.waveOutWrite(_output, _playing, (uint)sizeof(WAVEHDR));
            }
            if (error != 0)
            {
                Log.Write($"could not keep the sound output awake: error {error}");
                Close();
            }
        }
    }

    internal static unsafe void Close()
    {
        lock (Gate)
        {
            if (_output.IsNull) return;
            // Windows has to be done with the samples before they are freed.
            _ = PInvoke.waveOutReset(_output);
            _ = PInvoke.waveOutUnprepareHeader(_output, _playing, (uint)sizeof(WAVEHDR));
            _ = PInvoke.waveOutClose(_output);
            NativeMemory.Free(_playing);
            _playing = null;
            _output = default;
        }
    }

    /// One second of the faintest sound there is: a low tone, one step up and one step down. Not complete silence,
    /// because some outputs go to sleep when they are sent that.
    internal static short[] Inaudible()
    {
        const int halfWave = Rate / 50;
        return [.. Enumerable.Range(0, Rate).Select(i => (short)(i / halfWave % 2 == 0 ? 1 : -1))];
    }
}
