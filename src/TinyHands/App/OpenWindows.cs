using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TinyHands;

/// Another app's window, as the user knows it.
internal sealed record OpenWindow(HWND Hwnd, string Title);

/// Lists the windows the user could want to share: roughly the ones Alt+Tab shows.
internal static class OpenWindows
{
    /// The most recently used first.
    public static List<OpenWindow> List()
    {
        var found = new List<OpenWindow>();
        PInvoke.EnumWindows((window, _) =>
        {
            var style = (WINDOW_EX_STYLE)PInvoke.GetWindowLong(window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
            if (PInvoke.IsWindowVisible(window)
                && IsAppWindow(style, owned: !PInvoke.GetWindow(window, GET_WINDOW_CMD.GW_OWNER).IsNull)
                && !Win32.IsCloaked(window)
                && !IsOurs(window)
                && TitleOf(window) is { Length: > 0 } title
                && Win32.ClassName(window) != "Progman") // the desktop
            {
                found.Add(new OpenWindow(window, title));
            }
            return true;
        }, default);
        return found;
    }

    /// Whether it is an app's own window, not a palette, tooltip or dialog that belongs to one.
    internal static bool IsAppWindow(WINDOW_EX_STYLE style, bool owned) =>
        style.HasFlag(WINDOW_EX_STYLE.WS_EX_APPWINDOW)
        || (!owned && !style.HasFlag(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW) && !style.HasFlag(WINDOW_EX_STYLE.WS_EX_NOACTIVATE));

    private static unsafe bool IsOurs(HWND window)
    {
        uint process;
        _ = PInvoke.GetWindowThreadProcessId(window, &process);
        return process == Environment.ProcessId;
    }

    private static string TitleOf(HWND window)
    {
        Span<char> title = stackalloc char[256];
        return new string(title[..PInvoke.GetWindowText(window, title)]).Trim();
    }
}
