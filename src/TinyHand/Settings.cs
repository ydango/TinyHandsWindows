using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace TinyHand;

/// User preferences, stored as JSON in %APPDATA%\TinyHand\settings.json.
internal sealed class Settings
{
    public static readonly string Directory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TinyHand");

    private static string FilePath => Path.Combine(Directory, "settings.json");

    /// Hand length as a fraction of the screen height.
    public double PointerSize { get; set; } = Tuning.DefaultPointerSize;
    public bool ShowShadow { get; set; } = true;
    /// Seconds a finished stroke stays before fading. 0 keeps strokes until cleared.
    public double FadeSeconds { get; set; } = 3;
    public bool HandSound { get; set; } = true;
    public bool LaserSound { get; set; } = false;
    public string TapSound { get; set; } = "thock";
    public string Style { get; set; } = "lavender";
    public List<string> Pinned { get; set; } = new() { "lavender", "glove", "coral", "plush", "robot", "laser" };
    /// Hold Alt while clicking to send a real click.
    public bool AltClicksThrough { get; set; } = true;
    public bool DoubleShiftClickThrough { get; set; } = true;
    public bool ShowToolbar { get; set; } = true;
    public bool HintShown { get; set; }

    /// The pointer size slider's range: the hand's height as a fraction of the monitor's shorter side.
    public const double MinPointerSize = 0.06, MaxPointerSize = 0.3;

    [JsonIgnore] public static Settings Current { get; internal set; } = new();

    public static event Action? Changed;

    public static void Load() => Current = LoadFrom(FilePath);

    /// Reads settings from a file. A missing or unreadable file gives the defaults; out-of-range
    /// values are pulled back into range.
    internal static Settings LoadFrom(string path)
    {
        Settings result;
        try
        {
            result = File.Exists(path) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new Settings() : new Settings();
        }
        catch (Exception e)
        {
            Log.Write($"settings unreadable, using defaults: {e.Message}");
            result = new Settings();
        }
        result.PointerSize = double.IsFinite(result.PointerSize) ? Math.Clamp(result.PointerSize, MinPointerSize, MaxPointerSize) : Tuning.DefaultPointerSize;
        result.FadeSeconds = double.IsFinite(result.FadeSeconds) ? Math.Clamp(result.FadeSeconds, 0, 600) : 3;
        result.Pinned ??= new List<string>();
        if (result.Pinned.Count > 64) result.Pinned = result.Pinned.Take(64).ToList();
        result.Style ??= "lavender";
        result.TapSound ??= "thock";
        return result;
    }

    public static void Update(Action<Settings> change)
    {
        change(Current);
        Save();
        Changed?.Invoke();
    }

    public static void Save()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e)
        {
            Log.Write($"could not save settings: {e.Message}");
        }
    }

    // ---- launch at login (HKCU Run key) ----
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool LaunchAtLogin
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("TinyHand") is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value)
            {
                key.SetValue("TinyHand", $"\"{Environment.ProcessPath}\"");
            }
            else
            {
                key.DeleteValue("TinyHand", false);
            }
        }
    }
}

internal static class Log
{
    private static readonly object Gate = new();
    private static string FilePath => Path.Combine(Settings.Directory, "tinyhand.log");

    /// Tests turn this off so they never write to the user's log.
    internal static bool Enabled = true;

    public static void Write(string line)
    {
        if (!Enabled) return;
        try
        {
            lock (Gate)
            {
                System.IO.Directory.CreateDirectory(Settings.Directory);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > 512 * 1024)
                {
                    File.Move(FilePath, FilePath + ".old", true);
                }
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {line}{Environment.NewLine}");
            }
        }
        catch
        {
            // logging must never take the app down
        }
    }
}
