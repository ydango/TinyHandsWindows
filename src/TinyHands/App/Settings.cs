using System.Text.Json;
using System.Text.Json.Serialization;

namespace TinyHands;

/// User preferences, stored as JSON in settings.json.
internal sealed class Settings
{
    /// The folder for everything TinyHands writes: %APPDATA%\TinyHands, unless TinyHands is installed as a package.
    /// Only the tests change it, to stay away from the user's files.
    public static string Directory { get; internal set; } = AppPackage.DataFolder;

    private static string FilePath => Path.Combine(Directory, "settings.json");

    /// The hand's height as a fraction of the main monitor's shorter side.
    public double PointerSize { get; set; } = Tuning.DefaultPointerSize;
    public bool ShowShadow { get; set; } = true;
    /// Draw every hand on a bamboo cane instead of the stick in its own picture.
    public bool BambooHandle { get; set; } = true;
    /// Dragging draws with a broad yellow highlighter instead of a solid line.
    public bool Highlighter { get; set; }
    /// The colour of solid lines, from <see cref="InkColors"/>.
    public string InkColor { get; set; } = InkColors.DefaultId;
    /// How thick solid lines are, from <see cref="LineThicknesses"/>.
    public string LineThickness { get; set; } = LineThicknesses.DefaultId;
    /// Seconds a finished stroke stays before fading. 0 keeps strokes until cleared.
    public double FadeSeconds { get; set; } = DefaultFadeSeconds;
    public bool HandSound { get; set; } = true;
    public bool LaserSound { get; set; }

    /// Hands and the laser dot each remember whether they make the tap sound.
    public bool SoundFor(PointerStyle style) => style.IsLaser ? LaserSound : HandSound;

    public void SetSoundFor(PointerStyle style, bool on)
    {
        if (style.IsLaser) LaserSound = on; else HandSound = on;
    }
    public string TapSound { get; set; } = TinyHands.TapSound.DefaultId;
    public string Style { get; set; } = PointerStyles.DefaultId;
    public List<string> Pinned { get; set; } = [.. DefaultPinned];
    /// Hold Alt while clicking to send a real click.
    public bool AltClicksThrough { get; set; } = true;
    public bool DoubleShiftClickThrough { get; set; } = true;
    /// The hand works as the normal mouse: clicks go through from the start, and holding Alt draws.
    public bool HandAsMouse { get; set; }

    /// Whether holding Alt draws while clicks go through.
    public bool AltDraws() => AltClicksThrough || HandAsMouse;

    public bool ShowToolbar { get; set; } = true;
    /// Keep the toolbar out of screen shares and recordings.
    public bool HideToolbarFromViewers { get; set; }
    public bool HintShown { get; set; }
    /// The shortcuts the user has been told another app is using, from <see cref="TakenShortcuts"/>.
    public string TakenShortcutsShown { get; set; } = "";

    /// The toolbar's pointers until the user pins their own.
    private static readonly string[] DefaultPinned = [PointerStyles.DefaultId, "glove", "coral", "plush", "robot", PointerStyles.LaserId];

    // The settings above hold ids. These look them up, and cope with ids that are no longer there:
    // a custom hand that was deleted, or a file edited by hand.

    /// The pointer to use.
    public PointerStyle ChosenPointer() =>
        PointerStyles.Find(Style) ?? PointerStyles.Find(PointerStyles.DefaultId) ?? PointerStyles.All[0];

    /// The toolbar's pointers. Never empty, and never only the laser when nothing the user pinned is left.
    public IReadOnlyList<PointerStyle> PinnedPointers()
    {
        var pinned = Pinned.Select(PointerStyles.Find).OfType<PointerStyle>().Distinct().ToList();
        if (pinned.Count == 0)
        {
            pinned = DefaultPinned.Select(PointerStyles.Find).OfType<PointerStyle>().ToList();
            if (pinned.All(s => s.IsLaser))
            {
                pinned.Insert(0, PointerStyles.All[0]); // the hand art wasn't fetched: at least the drawn hand
            }
        }
        return pinned;
    }

    /// The colour of solid lines. An unknown one matches the pointer.
    public InkColor ChosenInk() => InkColors.Find(InkColor) ?? InkColors.All[0];

    /// How thick solid lines are. An unknown thickness is medium.
    public LineThickness ChosenThickness() => LineThicknesses.Find(LineThickness) ?? LineThicknesses.Find(LineThicknesses.DefaultId)!;

    /// The pointer size slider's range, as in <see cref="PointerSize"/>.
    public const double MinPointerSize = 0.06, MaxPointerSize = 0.3;
    private const double DefaultFadeSeconds = 4.5, MaxFadeSeconds = 600;

    /// The fade times to choose from, for <see cref="FadeSeconds"/>.
    public static readonly (string Title, double Seconds)[] FadeTimes =
        [("1 second", 1), ("3 seconds", 3), ("4.5 seconds", 4.5), ("6 seconds", 6), ("10 seconds", 10), ("Never", 0)];

    [JsonIgnore] public static Settings Current { get; internal set; } = new();

    public static event Action? Changed;

    public static void Load() => Current = LoadFrom(FilePath);

    /// Reads settings from a file. A missing or unreadable file gives the defaults; out-of-range
    /// values are pulled back into range. Saving replaces the file, so a copy of an unreadable one is kept.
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
            KeepCopy(path);
            result = new Settings();
        }
        result.PointerSize = double.IsFinite(result.PointerSize) ? Math.Clamp(result.PointerSize, MinPointerSize, MaxPointerSize) : Tuning.DefaultPointerSize;
        result.FadeSeconds = double.IsFinite(result.FadeSeconds) ? Math.Clamp(result.FadeSeconds, 0, MaxFadeSeconds) : DefaultFadeSeconds;
        result.Pinned ??= new List<string>();
        if (result.Pinned.Count > 64) result.Pinned = result.Pinned.Take(64).ToList();
        result.Style ??= PointerStyles.DefaultId;
        result.InkColor ??= InkColors.DefaultId;
        result.LineThickness ??= LineThicknesses.DefaultId;
        if (!TinyHands.TapSound.IsKnown(result.TapSound)) result.TapSound = TinyHands.TapSound.DefaultId;
        return result;
    }

    private static void KeepCopy(string path)
    {
        try
        {
            File.Copy(path, Path.ChangeExtension(path, ".damaged.json"), overwrite: true);
        }
        catch (Exception e)
        {
            Log.Write($"could not keep a copy of the unreadable settings: {e.Message}");
        }
    }

    public static void Update(Action<Settings> change)
    {
        change(Current);
        Save();
        Changed?.Invoke();
    }

    /// How TinyHands writes its JSON files: indented, so people can read them.
    internal static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// Writes a new file and then swaps it in, so a crash or power cut partway through leaves the old one whole.
    public static void Save()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            string unfinished = FilePath + ".new";
            using (var file = File.Create(unfinished))
            {
                JsonSerializer.Serialize(file, Current, Json);
                file.Flush(flushToDisk: true);
            }
            BusyFile.WhenFree(() => File.Move(unfinished, FilePath, overwrite: true));
        }
        catch (Exception e)
        {
            Log.Write($"could not save settings: {e.Message}");
        }
    }
}
