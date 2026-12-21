using static TinyHand.Native;

namespace TinyHand;

/// Hides the system pointer everywhere while the hand is on, by swapping every system
/// cursor for a blank one, and puts the user's cursor scheme back afterwards.
internal static class CursorHider
{
    private static readonly object Gate = new();
    private static bool _hidden;

    public static bool IsHidden { get { lock (Gate) return _hidden; } }

    public static void Hide()
    {
        lock (Gate)
        {
            if (_hidden)
            {
                return;
            }
            var and = Enumerable.Repeat((byte)0xFF, 32 * 32 / 8).ToArray();
            var xor = new byte[32 * 32 / 8];
            var blank = CreateCursor(IntPtr.Zero, 0, 0, 32, 32, and, xor);
            if (blank == IntPtr.Zero)
            {
                return;
            }
            foreach (var id in SystemCursorIds)
            {
                // SetSystemCursor takes ownership of the handle, so each id gets its own copy.
                SetSystemCursor(CopyIcon(blank), id);
            }
            DestroyCursor(blank);
            _hidden = true;
        }
    }

    public static void Show()
    {
        lock (Gate)
        {
            if (!_hidden)
            {
                return;
            }
            Restore();
            _hidden = false;
        }
    }

    /// Reloads the user's cursor scheme. Safe to call any time, also to repair
    /// blank cursors left behind by a crash.
    public static void Restore() => SystemParametersInfo(SPI_SETCURSORS, 0, IntPtr.Zero, 0);
}
