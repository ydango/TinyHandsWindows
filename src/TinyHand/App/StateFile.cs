using System.Text.Json;

namespace TinyHand;

/// %APPDATA%\TinyHand\state.json: what TinyHand is doing right now, for scripts and other tools
/// to read. Rewritten whenever something changes, and removed on quit.
internal static class StateFile
{
    public static string FilePath => Path.Combine(Settings.Directory, "state.json");

    private static readonly JsonSerializerOptions s_options = new() { WriteIndented = true };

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
            File.WriteAllText(FilePath, JsonSerializer.Serialize(state, s_options));
        }
        catch (Exception e)
        {
            Log.Write($"could not write state: {e.Message}");
        }
    }

    public static void Delete()
    {
        try { File.Delete(FilePath); }
        catch (IOException) { /* best effort: it is rewritten next start anyway */ }
        catch (UnauthorizedAccessException) { }
    }
}
