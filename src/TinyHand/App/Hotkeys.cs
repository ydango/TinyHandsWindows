using static TinyHand.Native;

namespace TinyHand;

/// System-wide keyboard shortcuts (Ctrl+Alt+H and friends). Windows delivers them as WM_HOTKEY
/// messages to a hidden message-only window, whichever app has the focus.
internal sealed class Hotkeys : NativeWindow, IDisposable
{
    private readonly Action<int> _onHotkey;
    private readonly HashSet<int> _registered = new();

    public Hotkeys(Action<int> onHotkey)
    {
        _onHotkey = onHotkey;
        CreateHandle(new CreateParams { Parent = new IntPtr(-3) }); // HWND_MESSAGE: never shown
    }

    /// Returns false if another app already owns the shortcut.
    public bool Register(int id, uint modifiers, int key)
    {
        if (_registered.Contains(id)) return true;
        bool ok = RegisterHotKey(Handle, id, modifiers | MOD_NOREPEAT, (uint)key);
        if (ok) _registered.Add(id);
        return ok;
    }

    public void Unregister(int id)
    {
        if (_registered.Remove(id)) UnregisterHotKey(Handle, id);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY)
        {
            _onHotkey((int)m.WParam);
            return;
        }
        base.WndProc(ref m);
    }

    public void Dispose() => DestroyHandle();
}
