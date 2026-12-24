using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TinyHands;

internal enum InputKind { Down, Up, Drag, InteractDown, InteractUp, PassThroughDown, ToggleClickThrough }

internal readonly record struct InputEvent(InputKind Kind, int X, int Y, MouseButtons Button);

/// Low-level mouse and keyboard hooks. While the pointer is on, clicks are swallowed (they become
/// taps) and reported to the overlay; the keyboard hook only watches for a double-tap of Shift.
///
/// Why a thread of its own: Windows calls a low-level hook on the thread that installed it, and
/// holds back *every* mouse event in the system until the callback returns. If that thread is
/// busy, the whole desktop's pointer stutters, and after a few slow calls Windows quietly removes
/// the hook. So this thread does nothing else, and the callbacks do little more than decide and enqueue; the
/// render thread does the work.
///
/// The hooks are installed only while the pointer is on, and removed the moment it turns off.
internal sealed class InputHook
{
    private const uint MsgInstall = PInvoke.WM_APP + 1;
    private const uint MsgUninstall = PInvoke.WM_APP + 2;

    private readonly ConcurrentQueue<InputEvent> _events = new();
    private readonly AutoResetEvent _wake;
    private readonly HOOKPROC _mouseProc; // kept in fields so the GC can't collect them while Windows holds them
    private readonly HOOKPROC _keyProc;
    private Thread? _thread;
    private uint _threadId;
    private HHOOK _mouseHook, _keyHook;

    private volatile bool _active;
    private volatile bool _suspended;
    private volatile bool _clickThrough;
    private volatile bool _altClicks = true;
    private volatile bool _altDraws = true;
    private volatile bool _doubleShift = true;
    private Rectangle[] _passThrough = Array.Empty<Rectangle>();

    // Touched only on the hook thread.
    private readonly ClickRouter _router = new();
    private readonly ShiftTapDetector _shiftTaps = new();

    public InputHook(AutoResetEvent wake)
    {
        _wake = wake;
        _mouseProc = MouseProc;
        _keyProc = KeyProc;
    }

    public bool TryDequeue(out InputEvent e) => _events.TryDequeue(out e);

    /// For tests: feed an event as if the hook had seen it.
    internal void Inject(InputEvent e) => _events.Enqueue(e);

    /// For tests: whether clicks are being watched yet. The hook thread installs the hooks a moment after <see cref="SetActive"/>.
    internal bool IsInstalled => !_mouseHook.IsNull;

    public bool ClickThrough { get => _clickThrough; set => _clickThrough = value; }
    public bool Suspended { get => _suspended; set => _suspended = value; }
    public bool AltClicks { set => _altClicks = value; }
    public bool AltDraws { set => _altDraws = value; }
    public bool DoubleShift { set => _doubleShift = value; }

    /// Screen rectangles (physical pixels) where clicks go to the app underneath: our toolbar, the taskbar.
    public Rectangle[] PassThrough { get => Volatile.Read(ref _passThrough); set => Volatile.Write(ref _passThrough, value); }

    public void Start()
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = PInvoke.GetCurrentThreadId();
            PInvoke.PeekMessage(out _, default, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE); // creates the thread's message queue, so PostThreadMessage can't be lost
            // Install and uninstall arrive as thread messages: hooks must be set and removed on this thread.
            ready.Set();
            while (PInvoke.GetMessage(out var msg, default, 0, 0) > 0)
            {
                if (msg.hwnd.IsNull && msg.message == MsgInstall)
                {
                    Install();
                    continue;
                }
                if (msg.hwnd.IsNull && msg.message == MsgUninstall)
                {
                    Uninstall();
                    continue;
                }
                PInvoke.TranslateMessage(msg);
                PInvoke.DispatchMessage(msg);
            }
            Uninstall();
        })
        {
            IsBackground = true,
            Name = "TinyHands input hook",
            Priority = ThreadPriority.Highest,
        };
        _thread.Start();
        ready.Wait();
    }

    public void SetActive(bool active, bool clickThrough = false)
    {
        _active = active;
        _clickThrough = clickThrough;
        PInvoke.PostThreadMessage(_threadId, active ? MsgInstall : MsgUninstall, default, default);
    }

    public void Stop()
    {
        _active = false;
        PInvoke.PostThreadMessage(_threadId, PInvoke.WM_QUIT, default, default);
    }

    private void Install()
    {
        // Re-install every time: Windows silently drops a hook that once ran too long.
        Uninstall();
        _router.Reset();
        _shiftTaps.Reset();
        var module = Win32.ThisModule;
        _mouseHook = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_MOUSE_LL, _mouseProc, module, 0);
        _keyHook = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_KEYBOARD_LL, _keyProc, module, 0);
        if (_mouseHook.IsNull)
        {
            Log.Write($"mouse hook failed: {Marshal.GetLastWin32Error()}");
        }
    }

    private void Uninstall()
    {
        if (!_mouseHook.IsNull && !_active) Log.Write("input hooks removed");
        if (!_mouseHook.IsNull) PInvoke.UnhookWindowsHookEx(_mouseHook);
        if (!_keyHook.IsNull) PInvoke.UnhookWindowsHookEx(_keyHook);
        _mouseHook = _keyHook = default;
    }

    private static MouseButtons Button(uint msg, uint mouseData) => msg switch
    {
        PInvoke.WM_LBUTTONDOWN or PInvoke.WM_LBUTTONUP => MouseButtons.Left,
        PInvoke.WM_RBUTTONDOWN or PInvoke.WM_RBUTTONUP => MouseButtons.Right,
        PInvoke.WM_MBUTTONDOWN or PInvoke.WM_MBUTTONUP => MouseButtons.Middle,
        PInvoke.WM_XBUTTONDOWN or PInvoke.WM_XBUTTONUP => (mouseData >> 16) == 1 ? MouseButtons.XButton1 : MouseButtons.XButton2,
        _ => MouseButtons.None,
    };

    private unsafe LRESULT MouseProc(int nCode, WPARAM wParam, LPARAM lParam)
    {
        if (nCode < 0 || !_active)
        {
            return PInvoke.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }
        var info = (MSLLHOOKSTRUCT*)lParam.Value;
        uint msg = (uint)wParam.Value;
        int x = info->pt.X, y = info->pt.Y;

        if (msg == PInvoke.WM_MOUSEMOVE)
        {
            if (_router.Move(x, y) is { } drag)
            {
                _events.Enqueue(drag);
            }
            _wake.Set();
            return PInvoke.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        bool down = msg is PInvoke.WM_LBUTTONDOWN or PInvoke.WM_RBUTTONDOWN or PInvoke.WM_MBUTTONDOWN or PInvoke.WM_XBUTTONDOWN;
        bool up = msg is PInvoke.WM_LBUTTONUP or PInvoke.WM_RBUTTONUP or PInvoke.WM_MBUTTONUP or PInvoke.WM_XBUTTONUP;
        var b = Button(msg, info->mouseData);
        if (b == MouseButtons.None || (!down && !up))
        {
            return PInvoke.CallNextHookEx(_mouseHook, nCode, wParam, lParam); // wheel etc.
        }

        bool swallow;
        InputEvent? report;
        if (down)
        {
            _shiftTaps.OtherInput();
            bool alt = Win32.KeyDown(VIRTUAL_KEY.VK_MENU);
            bool interact = ClickRouter.GoesThrough(_clickThrough, alt, _altClicks, _altDraws);
            swallow = _router.Down(b, x, y, _suspended, interact, IsOverPassThrough(x, y), out report);
            // Here and not on the render thread: if that is busy, Alt could be up again before it gets round to this.
            if (swallow && alt) Win32.KeepAltFromOpeningMenu();
        }
        else
        {
            swallow = _router.Up(b, x, y, out report);
        }
        if (report is { } e)
        {
            Post(e);
        }
        return swallow ? (LRESULT)1 : PInvoke.CallNextHookEx(_mouseHook, nCode, wParam, lParam); // non-zero: Windows drops the event
    }

    private unsafe LRESULT KeyProc(int nCode, WPARAM wParam, LPARAM lParam)
    {
        if (nCode >= 0 && _active && _doubleShift)
        {
            var info = (KBDLLHOOKSTRUCT*)lParam.Value;
            var vk = (VIRTUAL_KEY)info->vkCode;
            bool isShift = vk is VIRTUAL_KEY.VK_SHIFT or VIRTUAL_KEY.VK_LSHIFT or VIRTUAL_KEY.VK_RSHIFT;
            if (_shiftTaps.Key(isShift, info->flags.HasFlag(KBDLLHOOKSTRUCT_FLAGS.LLKHF_UP), Environment.TickCount64, _router.DrawingHeld))
            {
                _clickThrough = !_clickThrough;
                Post(new InputEvent(InputKind.ToggleClickThrough, 0, 0, MouseButtons.None));
            }
        }
        return PInvoke.CallNextHookEx(_keyHook, nCode, wParam, lParam);
    }

    private void Post(InputEvent e)
    {
        _events.Enqueue(e);
        _wake.Set();
    }

    /// Whether a screen point is somewhere clicks go through. Runs inside the hook, so no allocations.
    public bool IsOverPassThrough(int x, int y)
    {
        foreach (var r in PassThrough)
        {
            if (r.Contains(x, y)) return true;
        }
        return false;
    }
}
