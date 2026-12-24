using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TinyHands;

/// Another app's window, as the user knows it.
internal sealed record OpenWindow(HWND Hwnd, string Title);

/// Lists the windows the user could want to share: roughly the ones Alt+Tab shows.
internal static class OpenWindows
{
    private const int LongestTitle = 60;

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

    /// The window the user most likely means by "this one": see <see cref="Choose"/>. `ours` is one of our own windows, to tell which monitor they are looking at.
    public static OpenWindow? InFront(HWND ours)
    {
        var monitor = PInvoke.MonitorFromWindow(ours, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
        var active = PInvoke.GetAncestor(PInvoke.GetForegroundWindow(), GET_ANCESTOR_FLAGS.GA_ROOTOWNER); // a dialog counts as its app's window
        return Choose(List().Where(w => !PInvoke.IsIconic(w.Hwnd)).Select(w => new Candidate(w,
            IsHere: PInvoke.MonitorFromWindow(w.Hwnd, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST) == monitor,
            IsActive: w.Hwnd == active,
            Floats: ((WINDOW_EX_STYLE)PInvoke.GetWindowLong(w.Hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE)).HasFlag(WINDOW_EX_STYLE.WS_EX_TOPMOST))));
    }

    /// <param name="IsHere">It is on the monitor the user is looking at.</param>
    /// <param name="IsActive">It has the keyboard.</param>
    /// <param name="Floats">It always stays above other windows, as a video call's small panels do.</param>
    internal readonly record struct Candidate(OpenWindow Window, bool IsHere, bool IsActive, bool Floats);

    /// One on this monitor if there is any: while clicks are taps, pointing at a window doesn't make it the active one.
    /// Then the active window, then the one in front, but not one that only floats there. Null if there are none.
    internal static OpenWindow? Choose(IEnumerable<Candidate> fromFrontToBack) =>
        fromFrontToBack.OrderByDescending(c => c.IsHere).ThenByDescending(c => c.IsActive).ThenBy(c => c.Floats).FirstOrDefault().Window;

    /// A window's title, short enough to show in a line of text.
    public static string Shorten(string title) => title.Length > LongestTitle ? title[..(LongestTitle - 1)].TrimEnd() + "…" : title;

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
