using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TinyHands;

/// Finds Windows' own pop-ups while they are open: Search, Start, notifications, quick settings.
///
/// Windows stacks windows in layers it calls bands. Every ordinary app window is in the desktop
/// band, "always on top" ones included, and the system's pop-ups are in higher bands. So the hand
/// can never be drawn over them, and a click there must go through: the user would otherwise tap
/// a list they can't see the hand on, and nothing in it would open.
internal static unsafe class SystemPopups
{
    private const uint DesktopBand = 1;
    private const uint UiAccessBand = 2; // accessibility tools, which may cover the screen with a see-through window
    private const int MaxWindows = 5000; // the window list can change while we walk it; never loop forever

    private static bool s_bandsUnavailable;

    /// The screen rectangles of the pop-ups open right now. Usually none.
    public static List<Rectangle> Find()
    {
        var found = new List<Rectangle>();
        if (s_bandsUnavailable)
        {
            return found;
        }
        try
        {
            // FindWindowEx, because EnumWindows leaves these windows out.
            HWND window = default;
            for (int i = 0; i < MaxWindows; i++)
            {
                window = PInvoke.FindWindowEx(default, window, null, null);
                if (window.IsNull)
                {
                    break;
                }
                if (PInvoke.IsWindowVisible(window)
                    && GetWindowBand(window, out uint band)
                    && PInvoke.GetWindowRect(window, out var rect)
                    && BlocksPointer(band, ExtendedStyle(window), rect)
                    && !IsCloaked(window))
                {
                    found.Add(rect);
                }
            }
        }
        catch (EntryPointNotFoundException)
        {
            s_bandsUnavailable = true;
            Log.Write("this Windows version doesn't report window bands; clicks won't reach Search or Start while the pointer is on");
        }
        return found;
    }

    /// Whether a visible window is above the hand and takes clicks there.
    internal static bool BlocksPointer(uint band, WINDOW_EX_STYLE style, Rectangle rect) =>
        band > DesktopBand
        && band != UiAccessBand
        && rect.Width > 1 && rect.Height > 1 // placeholders that are always there
        && !style.HasFlag(WINDOW_EX_STYLE.WS_EX_TRANSPARENT); // clicks fall through it anyway

    private static WINDOW_EX_STYLE ExtendedStyle(HWND window) =>
        (WINDOW_EX_STYLE)PInvoke.GetWindowLong(window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);

    /// Windows keeps closed pop-ups around as "visible" windows, but cloaked: not actually shown.
    private static bool IsCloaked(HWND window)
    {
        uint cloaked = 0;
        return PInvoke.DwmGetWindowAttribute(window, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, &cloaked, sizeof(uint)).Succeeded && cloaked != 0;
    }

    // Declared by hand because Microsoft doesn't document it, so CsWin32 doesn't know it. It has been
    // in user32 since Windows 8, and Find() copes if it ever goes away.
    [DllImport("user32.dll")]
    private static extern BOOL GetWindowBand(HWND window, out uint band);
}
