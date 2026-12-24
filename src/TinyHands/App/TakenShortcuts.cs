namespace TinyHands;

/// Tells the user when another app already has one of our shortcuts, and what to do instead. Only once
/// for the same shortcuts, or it would appear every time TinyHands starts with Windows.
internal static class TakenShortcuts
{
    /// What to tell the user now, or null if there is nothing new.
    public static string? News(bool toggleTaken, bool clearTaken, bool undoTaken)
    {
        var names = new List<string>();
        var lines = new List<string>();
        void Add(string name, string instead)
        {
            names.Add(name);
            lines.Add($"{name} won't work. {instead}");
        }
        if (toggleTaken) Add("Ctrl+Alt+H", "Click the tray icon to turn the pointer on or off.");
        if (clearTaken) Add("Ctrl+Alt+X", "Right-click the tray icon to clear the drawing.");
        if (undoTaken) Add("Ctrl+Alt+Z", "Right-click the tray icon to undo.");

        string taken = string.Join(", ", names);
        if (taken == Settings.Current.TakenShortcutsShown)
        {
            return null;
        }
        Settings.Update(s => s.TakenShortcutsShown = taken);
        return lines.Count == 0 ? null : string.Join(Environment.NewLine, lines);
    }
}
