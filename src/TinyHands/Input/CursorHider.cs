using Windows.Win32;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TinyHands;

/// Hides the system pointer everywhere while the hand is on, by swapping every system
/// cursor for a blank one, and puts the user's cursor scheme back afterwards.
///
/// Why not ShowCursor(false): that only hides the cursor over our own windows, and our overlay
/// is click-through, so the cursor is always over somebody else's. SetSystemCursor changes the
/// cursor for the whole session, which is also why it must always be undone: on turning off,
/// on quit, on a crash, and at the next start in case a crash got past all of those.
internal static class CursorHider
{
    private static readonly object Gate = new();
    private static bool _hidden;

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
            HCURSOR blank;
            unsafe
            {
                fixed (byte* andPlane = and, xorPlane = xor)
                {
                    blank = PInvoke.CreateCursor(default, 0, 0, 32, 32, andPlane, xorPlane);
                }
            }
            if (blank.IsNull)
            {
                return;
            }
            foreach (var id in Win32.SystemCursors)
            {
                // SetSystemCursor takes ownership of the handle, so each id gets its own copy.
                PInvoke.SetSystemCursor((HCURSOR)(IntPtr)PInvoke.CopyIcon(blank), id);
            }
            PInvoke.DestroyCursor(blank);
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
    public static void Restore() => Reload();

    /// Only the tests change it, to leave the real cursors alone.
    internal static Action Reload { get; set; } = () => PInvoke.SystemParametersInfo(SYSTEM_PARAMETERS_INFO_ACTION.SPI_SETCURSORS, 0, 0);
}
