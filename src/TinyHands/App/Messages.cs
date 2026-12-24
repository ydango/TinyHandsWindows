namespace TinyHands;

/// A Windows notification from the tray icon.
internal sealed record Notice(string Title, string Text, ToolTipIcon Icon = ToolTipIcon.None, int Ms = 5000);

/// A line of text on the toolbar, next to the buttons.
internal sealed record ToolbarHint(string Text, int Ms);

/// Decides what to tell the user and when: a welcome the first time, and which shortcuts another app has taken.
/// It remembers in the settings what it has said, so it doesn't say it again.
internal static class Messages
{
    private const string Instructions = "Click the tray icon or press Ctrl+Alt+H to turn the pointer on.";
    private const string EscTaken = "Another app is using Esc: click ✕ to exit";

    public static readonly Notice AlreadyRunning = new("TinyHands is already running", Instructions, Ms: 3000);

    public static readonly Notice TurnedOff = new("TinyHands turned the pointer off",
        "Something went wrong, so your mouse and cursor were given back. Turn it on again when you like.", ToolTipIcon.Warning);

    public static readonly Notice NowShare = new($"Now share “{SharedView.Title}”",
        $"In your call, choose the window called “{SharedView.Title}”. It shows the window you picked, with the hand on it.", Ms: 8000);

    /// The same, on the toolbar.
    public static readonly ToolbarHint NowShareHint = new($"Now share “{SharedView.Title}” in your call", 8000);

    /// What to say when the window to share was already open and shows this one now.
    public static ToolbarHint Shows(OpenWindow window) => new($"“{SharedView.Title}” shows “{OpenWindows.Shorten(window.Title)}”", 4000);

    public static readonly ToolbarHint NothingToShare = new("There is no window here to share", 3000);

    public static readonly Notice SharedWindowClosed = new("The window you were sharing has closed",
        "To share another one, right-click the tray icon and choose Share one window.");

    /// What to say when TinyHands has started.
    public static List<Notice> Started(bool toggleWorks, bool clearWorks, bool undoWorks)
    {
        var notices = new List<Notice>();
        if (!Settings.Current.HintShown)
        {
            notices.Add(new Notice("TinyHands is in the tray", Instructions, Ms: 6000));
        }
        if (TakenShortcuts.News(!toggleWorks, !clearWorks, !undoWorks) is { } news)
        {
            notices.Add(new Notice("Another app is using a TinyHands shortcut", news, ToolTipIcon.Warning));
        }
        return notices;
    }

    /// The reminder that stays on the toolbar while clicks go through.
    public static string ClicksGoThrough => Settings.Current.HandAsMouse ? "Hold Alt to draw" : "Click-through";

    /// What to say when clicks have started or stopped going through, and how to change that.
    public static ToolbarHint ClickThrough(bool on)
    {
        var parts = new List<string> { on ? "Clicks go through" : "Taps" };
        if (on && Settings.Current.AltDraws()) parts.Add("hold Alt to draw");
        if (Settings.Current.DoubleShiftClickThrough) parts.Add("double-tap Shift to " + (on ? "tap again" : "click through"));
        return new ToolbarHint(string.Join(" · ", parts), on ? 3000 : 1800);
    }

    /// What to say when the pointer has been turned on: how to use it the first time, and how to turn it off
    /// if Esc doesn't work. The notice is for when there is no toolbar to say that on.
    public static (ToolbarHint? Hint, Notice? Notice) PointerOn(bool escWorks)
    {
        ToolbarHint? hint = escWorks ? null : new ToolbarHint(EscTaken, 5000);
        if (!Settings.Current.HintShown)
        {
            Settings.Update(s => s.HintShown = true);
            string clicks = Settings.Current.HandAsMouse
                ? "Click as usual · Alt+drag to draw · Ctrl for an arrow · Shift for the highlighter · "
                : "Click to tap · Drag to draw · Ctrl for an arrow · Shift for the highlighter · Alt+click to click for real · ";
            hint = new ToolbarHint(clicks + (escWorks ? "Esc to exit" : EscTaken), 10000);
        }
        var notice = escWorks || Settings.Current.ShowToolbar
            ? null
            : new Notice("Another app is using Esc", "Click the tray icon to turn the pointer off.", ToolTipIcon.Warning);
        return (hint, notice);
    }
}
