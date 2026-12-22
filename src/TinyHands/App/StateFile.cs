using System.Text.Json;

namespace TinyHands;

/// state.json: what TinyHands is doing right now, for scripts and other tools
/// to read. Rewritten whenever something changes, and removed on quit.
internal static class StateFile
{
    public static string FilePath => Path.Combine(Settings.Directory, "state.json");

    public static void Write(bool on, PointerStyle style, bool sound, bool clickThrough)
    {
        try
        {
            var state = new
            {
                pid = Environment.ProcessId,
                on,
                style = style.Id,
                sound,
                clickThrough,
                pen = Settings.Current.Highlighter ? "highlighter" : "line",
                styles = PointerStyles.All.Select(s => new
                {
                    id = s.Id,
                    name = s.Title,
                    type = s.Kind switch { StyleKind.Laser => "laser", StyleKind.Custom => "custom", _ => "hand" },
                }),
            };
            Directory.CreateDirectory(Settings.Directory);
            WriteWhenFree(JsonSerializer.Serialize(state, Settings.Json));
        }
        catch (Exception e)
        {
            Log.Write($"could not write state: {e.Message}");
        }
    }

    /// A script may be reading the file right now, which blocks writing. It is done in a moment, so try again.
    private static void WriteWhenFree(string text)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.WriteAllText(FilePath, text);
                return;
            }
            catch (IOException) when (attempt < 6)
            {
                Thread.Sleep(20);
            }
        }
    }

    public static void Delete()
    {
        try { File.Delete(FilePath); }
        catch (IOException) { /* best effort: it is rewritten next start anyway */ }
        catch (UnauthorizedAccessException) { }
    }
}
