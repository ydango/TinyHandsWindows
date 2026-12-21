using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using static TinyHand.Native;

namespace TinyHand;

internal enum InputKind { Down, Up, Drag, InteractDown, InteractUp, PassThroughDown, ToggleClickThrough }

internal readonly record struct InputEvent(InputKind Kind, int X, int Y, bool Left);

/// Low-level mouse and keyboard hooks. While the pointer is on, clicks are swallowed (they become
/// taps) and reported to the overlay; the keyboard hook only watches for a double-tap of Shift.
///
/// Why a thread of its own: Windows calls a low-level hook on the thread that installed it, and
/// holds back *every* mouse event in the system until the callback returns. If that thread is
/// busy, the whole desktop's pointer stutters, and after a few slow calls Windows quietly removes
/// the hook. So this thread does nothing else, and the callbacks only decide and enqueue; the
/// render thread does the work.
///
/// The hooks are installed only while the pointer is on, and removed the moment it turns off.
internal sealed class InputHook
{
    private const uint MsgInstall = WM_APP + 1;
    private const uint MsgUninstall = WM_APP + 2;

    private readonly ConcurrentQueue<InputEvent> _events = new();
    private readonly AutoResetEvent _wake;
    private readonly HookProc _mouseProc;
    private readonly HookProc _keyProc;
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _mouseHook, _keyHook;

    private volatile bool _active;
    private volatile bool _suspended;
    private volatile bool _clickThrough;
    private volatile bool _altClicks = true;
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

    public bool ClickThrough { get => _clickThrough; set => _clickThrough = value; }
    public bool Suspended { get => _suspended; set => _suspended = value; }
    public bool AltClicks { set => _altClicks = value; }
    public bool DoubleShift { set => _doubleShift = value; }
    public bool IsInstalled => _mouseHook != IntPtr.Zero;

    /// Screen rectangles (physical pixels) where clicks go to the app underneath: our toolbar, the taskbar.
    public Rectangle[] PassThrough { get => Volatile.Read(ref _passThrough); set => Volatile.Write(ref _passThrough, value); }

    public void Start()
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            PeekMessage(out _, IntPtr.Zero, 0, 0, 0); // creates the thread's message queue, so PostThreadMessage can't be lost
            // Install and uninstall arrive as thread messages: hooks must be set and removed on this thread.
            ready.Set();
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.hwnd == IntPtr.Zero && msg.message == MsgInstall)
                {
                    Install();
                    continue;
                }
                if (msg.hwnd == IntPtr.Zero && msg.message == MsgUninstall)
                {
                    Uninstall();
                    continue;
                }
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
            Uninstall();
        })
        {
            IsBackground = true,
            Name = "TinyHand input hook",
            Priority = ThreadPriority.Highest,
        };
        _thread.Start();
        ready.Wait();
    }

    public void SetActive(bool active)
    {
        _active = active;
        _clickThrough = false;
        PostThreadMessage(_threadId, active ? MsgInstall : MsgUninstall, IntPtr.Zero, IntPtr.Zero);
    }

    public void Stop()
    {
        _active = false;
        PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
    }

    private void Install()
    {
        // Re-install every time: Windows silently drops a hook that once ran too long.
        Uninstall();
        _router.Reset();
        _shiftTaps.Reset();
        var mod = GetModuleHandle(null);
        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, mod, 0);
        _keyHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyProc, mod, 0);
        if (_mouseHook == IntPtr.Zero)
        {
            Log.Write($"mouse hook failed: {Marshal.GetLastWin32Error()}");
        }
    }

    private void Uninstall()
    {
        if (_mouseHook != IntPtr.Zero && !_active) Log.Write("input hooks removed");
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        if (_keyHook != IntPtr.Zero) UnhookWindowsHookEx(_keyHook);
        _mouseHook = _keyHook = IntPtr.Zero;
    }

    private static int Button(uint msg, uint mouseData) => msg switch
    {
        WM_LBUTTONDOWN or WM_LBUTTONUP => 0,
        WM_RBUTTONDOWN or WM_RBUTTONUP => 1,
        WM_MBUTTONDOWN or WM_MBUTTONUP => 2,
        WM_XBUTTONDOWN or WM_XBUTTONUP => (mouseData >> 16) == 1 ? 3 : 4,
        _ => -1,
    };

    private unsafe IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0 || !_active)
        {
            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }
        var info = (MSLLHOOKSTRUCT*)lParam;
        uint msg = (uint)wParam;
        int x = info->pt.X, y = info->pt.Y;

        if (msg == WM_MOUSEMOVE)
        {
            if (_router.Move(x, y) is { } drag)
            {
                _events.Enqueue(drag);
            }
            _wake.Set();
            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        bool down = msg is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN or WM_XBUTTONDOWN;
        bool up = msg is WM_LBUTTONUP or WM_RBUTTONUP or WM_MBUTTONUP or WM_XBUTTONUP;
        int b = Button(msg, info->mouseData);
        if (b < 0 || (!down && !up))
        {
            return CallNextHookEx(_mouseHook, nCode, wParam, lParam); // wheel etc.
        }

        bool swallow;
        InputEvent? report;
        if (down)
        {
            _shiftTaps.OtherInput();
            bool interact = _clickThrough || (_altClicks && KeyDown(VK_MENU));
            swallow = _router.Down(b, x, y, _suspended, interact, Contains(PassThrough, x, y), out report);
        }
        else
        {
            swallow = _router.Up(b, x, y, out report);
        }
        if (report is { } e)
        {
            Post(e);
        }
        return swallow ? 1 : CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private unsafe IntPtr KeyProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _active && _doubleShift)
        {
            var info = (KBDLLHOOKSTRUCT*)lParam;
            uint vk = info->vkCode;
            bool isShift = vk is VK_SHIFT or VK_LSHIFT or VK_RSHIFT;
            if (_shiftTaps.Key(isShift, (info->flags & LLKHF_UP) != 0, Environment.TickCount64))
            {
                _clickThrough = !_clickThrough;
                Post(new InputEvent(InputKind.ToggleClickThrough, 0, 0, false));
            }
        }
        return CallNextHookEx(_keyHook, nCode, wParam, lParam);
    }

    private void Post(InputEvent e)
    {
        _events.Enqueue(e);
        _wake.Set();
    }

    private static bool Contains(Rectangle[] rects, int x, int y)
    {
        foreach (var r in rects)
        {
            if (r.Contains(x, y)) return true;
        }
        return false;
    }
}
