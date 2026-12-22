using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TinyHands;

/// What a <see cref="RenderThread"/> runs. All of these are called on the render thread.
internal interface IFrameSource
{
    /// Once, on the new thread, before anything else.
    void Started();

    /// Every time round the loop, before posted work runs.
    void BeforeWork();

    /// Whether to draw frames at all (false while the pointer is off).
    bool WantsFrames { get; }

    /// Draws one frame. Returns true while something is still moving, so the next frame
    /// follows at the display's refresh rate rather than waiting for input.
    bool Frame();

    /// Once, as the thread ends.
    void Stopping();
}

/// A thread with its own Windows message queue that owns the overlay windows. Other threads
/// never touch those windows: they <see cref="Post"/> work here instead.
///
/// The loop draws one frame per display refresh while something moves (paced by DwmFlush),
/// and sleeps until it is woken (by posted work, input, or the idle tick) when nothing does.
/// Each time round it records a heartbeat, which the watchdog reads to spot a stuck thread.
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "_wake is kept until the process ends: the input hook can still signal it while TinyHands shuts down.")]
internal sealed class RenderThread
{
    private readonly IFrameSource _source;
    private readonly ConcurrentQueue<Action> _work = new();
    private readonly AutoResetEvent _wake = new(false);
    private Thread? _thread;
    private volatile bool _quit;
    private long _heartbeat = Environment.TickCount64;

    public RenderThread(IFrameSource source) => _source = source;

    /// Set it to wake the loop early, for example when input arrives.
    public AutoResetEvent Wake => _wake;

    public bool IsStarted => _thread != null;
    public bool IsCurrent => Thread.CurrentThread == _thread;

    /// How long ago the loop last went round, in milliseconds.
    public long HeartbeatAge => Environment.TickCount64 - Volatile.Read(ref _heartbeat);

    public void Start()
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(ready))
        {
            IsBackground = true,
            Name = "TinyHands render",
            Priority = ThreadPriority.AboveNormal,
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();
    }

    /// Runs `action` on the render thread, soon.
    public void Post(Action action)
    {
        _work.Enqueue(action);
        _wake.Set();
    }

    public void Stop(int timeoutMs)
    {
        _quit = true;
        _wake.Set();
        _thread?.Join(timeoutMs);
    }

    private unsafe void Run(ManualResetEventSlim ready)
    {
        _ = PInvoke.timeBeginPeriod(1); // 1 ms timer resolution, so frame pacing sleeps are accurate
        _source.Started();
        ready.Set();
        var wakeHandle = (HANDLE)_wake.SafeWaitHandle.DangerousGetHandle();
        while (!_quit)
        {
            Volatile.Write(ref _heartbeat, Environment.TickCount64);
            _source.BeforeWork();
            PumpMessages();
            while (_work.TryDequeue(out var action))
            {
                try { action(); }
                catch (Exception e) { Log.Write($"render thread work failed: {e}"); }
            }

            bool moving = false;
            if (_source.WantsFrames)
            {
                try { moving = _source.Frame(); }
                catch (Exception e) { Log.Write($"frame failed: {e}"); }
            }

            if (_quit)
            {
                break;
            }
            if (moving)
            {
                if (PInvoke.DwmFlush().Failed) Thread.Sleep(8); // wait for the next display refresh
            }
            else
            {
                // Sleep until woken. While frames are wanted, still look every idle tick so the hand
                // follows a cursor that moved without any input event reaching us.
                uint timeout = _source.WantsFrames ? Tuning.IdleTickMs : 0xFFFFFFFF;
                PInvoke.MsgWaitForMultipleObjectsEx(1, &wakeHandle, timeout, QUEUE_STATUS_FLAGS.QS_ALLINPUT, MSG_WAIT_FOR_MULTIPLE_OBJECTS_EX_FLAGS.MWMO_INPUTAVAILABLE);
            }
        }
        _source.Stopping();
        _ = PInvoke.timeEndPeriod(1);
    }

    private static void PumpMessages()
    {
        while (PInvoke.PeekMessage(out var msg, default, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
        {
            PInvoke.TranslateMessage(msg);
            PInvoke.DispatchMessage(msg);
        }
    }
}
