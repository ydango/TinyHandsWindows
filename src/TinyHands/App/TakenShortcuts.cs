namespace TinyHands;

/// Tells the user when another app already has one of our shortcuts, and what to do instead. Only once
/// for the same shortcuts, or it would appear every time TinyHands starts with Windows.
internal static class TakenShortcuts
{
    /// What to tell the user now, or null if there is nothing new.
    public static string? News(bool toggleTaken, bool clearTaken)
    {
        string taken = (toggleTaken, clearTaken) switch
        {
            (true, true) => "Ctrl+Alt+H, Ctrl+Alt+X",
            (true, false) => "Ctrl+Alt+H",
            (false, true) => "Ctrl+Alt+X",
            _ => "",
        };
        if (taken == Settings.Current.TakenShortcutsShown)
        {
            return null;
        }
        Settings.Update(s => s.TakenShortcutsShown = taken);
        var lines = new List<string>();
        if (toggleTaken) lines.Add("Ctrl+Alt+H won't work. Click the tray icon to turn the pointer on or off.");
        if (clearTaken) lines.Add("Ctrl+Alt+X won't work. Right-click the tray icon to clear the drawing.");
        return lines.Count == 0 ? null : string.Join(Environment.NewLine, lines);
    }
}
