using Windows.Win32;
using Windows.Win32.Foundation;

namespace TinyHands;

/// The parts of the screen where clicks always go through and the normal cursor shows: the taskbars, Windows'
/// open pop-ups and our own windows. Tells `changed` about all of them together whenever any has moved.
/// Used only on the render thread.
internal sealed class PassThroughAreas(Action<Rectangle[]> changed)
{
    private Rectangle[] _taskbars = [], _popups = [], _ownWindows = [];

    /// Where the toolbar and the settings window are.
    public void SetOwnWindows(Rectangle[] windows) => Update(ref _ownWindows, windows);

    public void FindTaskbars() => Update(ref _taskbars, Taskbars());

    /// Looks for an open Search, Start and the like.
    public void FindPopups() => Update(ref _popups, [.. SystemPopups.Find()]);

    private void Update(ref Rectangle[] areas, Rectangle[] now)
    {
        if (now.SequenceEqual(areas))
        {
            return;
        }
        areas = now;
        changed([.. _taskbars, .. _popups, .. _ownWindows]);
    }

    /// The taskbar on the main monitor, and the ones on the others.
    private static Rectangle[] Taskbars()
    {
        var found = new List<Rectangle>();
        var main = PInvoke.FindWindow("Shell_TrayWnd", null);
        if (!main.IsNull && PInvoke.GetWindowRect(main, out var area)) found.Add(area);
        HWND other = default;
        while (!(other = PInvoke.FindWindowEx(default, other, "Shell_SecondaryTrayWnd", null)).IsNull)
        {
            if (PInvoke.GetWindowRect(other, out area)) found.Add(area);
        }
        return [.. found];
    }
}
