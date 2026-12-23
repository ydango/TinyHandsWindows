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
            var blank = CreateBlank();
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

    /// A cursor that draws nothing, in full colour with transparency, like Windows' own arrow. The older two-colour kind
    /// draws nothing either, but video call apps draw the cursor themselves, and one showed it as a black square.
    internal static unsafe HCURSOR CreateBlank()
    {
        const int size = 32;
        var pixels = new uint[size * size];
        pixels[0] = 0x01000000; // too faint to see. With no opacity at all, an app may think there is no transparency.
        var mask = new byte[size * size / 8];
        Array.Fill(mask, (byte)0xFF); // for apps that ignore the transparency
        fixed (uint* colorBits = pixels)
        fixed (byte* maskBits = mask)
        {
            var info = new ICONINFO
            {
                fIcon = false,
                hbmMask = PInvoke.CreateBitmap(size, size, 1, 1, maskBits),
                hbmColor = PInvoke.CreateBitmap(size, size, 1, 32, colorBits),
            };
            var cursor = PInvoke.CreateIconIndirect(&info); // copies both pictures
            PInvoke.DeleteObject(info.hbmMask);
            PInvoke.DeleteObject(info.hbmColor);
            return (HCURSOR)(IntPtr)cursor;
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
