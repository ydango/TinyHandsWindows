namespace TinyHands;

internal enum StyleKind { Hand, Custom, Laser }

internal sealed record PointerStyle(string Id, string Title, Color Ink, StyleKind Kind, string? ImagePath)
{
    public bool IsLaser => Kind == StyleKind.Laser;
}

/// The list of pointers: the built-in drawn hand, the TinyHands hand set (if its art was
/// fetched into assets\), the user's own PNGs in %APPDATA%\TinyHands\hands, and the laser dot.
internal static class PointerStyles
{
    public static readonly Color Purple = Color.FromArgb(135, 84, 242);
    public static readonly Color Red = Color.FromArgb(255, 41, 31);

    public const string ClassicId = "classic";
    public const string LaserId = "laser";
    public const string DefaultId = "lavender";

    /// The toolbar's pointers until the user pins their own.
    public static readonly string[] DefaultPinned = [DefaultId, "glove", "coral", "plush", "robot", LaserId];

    private static Color Hex(int v) => Color.FromArgb((v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF);

    private static readonly (string id, string title, Color ink)[] BuiltIn =
    {
        ("lavender", "Lavender toy", Purple),
        ("glove", "Cursor glove", Purple),
        ("coral", "Coral vinyl", Red),
        ("plush", "Plush", Hex(0x2F86F0)),
        ("robot", "Robot", Hex(0x16A87A)),
        ("pink", "Bubblegum", Hex(0xEE4F98)),
        ("blue", "Sky", Hex(0x2F86F0)),
        ("mint", "Mint", Hex(0x16A87A)),
        ("lemon", "Lemon", Hex(0xF2B705)),
        ("black", "Midnight", Hex(0x1D1D21)),
        ("chrome", "Chrome", Hex(0x6B7380)),
        ("holo", "Holo", Purple),
        ("fuzzy", "Fuzzy", Purple),
        ("wood", "Wood", Hex(0x9A5E2C)),
        ("marble", "Marble", Hex(0x6B7380)),
        ("terrazzo", "Terrazzo", Hex(0xF0561D)),
        ("glass", "Glass", Hex(0x1597E5)),
        ("jelly", "Jelly", Hex(0xA33FE6)),
        ("pastel", "Pastel", Hex(0xEE4F98)),
        ("pixel", "Pixel", Hex(0x1D1D21)),
        ("lowpoly", "Low poly", Purple),
        ("knit", "Knit", Purple),
        ("skeleton", "Skeleton", Hex(0x9A5E2C)),
        ("astro", "Astronaut", Hex(0x2F86F0)),
        ("space", "Space", Red),
        ("monster", "Monster", Hex(0x3E9E2E)),
        ("water", "Water", Hex(0x1597E5)),
        ("lava", "Lava", Hex(0xF0561D)),
        ("grass", "Grass", Hex(0x3E9E2E)),
        ("cactus", "Cactus", Hex(0x3E9E2E)),
        ("choco", "Chocolate", Hex(0x9A5E2C)),
        ("cloud", "Cloud", Hex(0x2F86F0)),
        ("mech", "Mech", Hex(0xF0561D)),
        ("neon", "Neon", Hex(0xE0309A)),
        ("leaf", "Leaf", Hex(0x3E9E2E)),
        ("cookie", "Gingerbread", Hex(0x9A5E2C)),
    };

    public static string AssetsDirectory => Path.Combine(AppContext.BaseDirectory, "assets");
    public static string CustomDirectory => Path.Combine(Settings.Directory, "hands");

    private static List<PointerStyle>? _all;

    public static IReadOnlyList<PointerStyle> All => _all ??= Build();

    public static void Reload() => _all = null;

    private static List<PointerStyle> Build()
    {
        var list = new List<PointerStyle> { new(ClassicId, "Classic", Purple, StyleKind.Hand, null) };
        foreach (var (id, title, ink) in BuiltIn)
        {
            var path = Path.Combine(AssetsDirectory, $"hand_{id}.png");
            if (File.Exists(path))
            {
                list.Add(new PointerStyle(id, title, ink, StyleKind.Hand, path));
            }
        }
        try
        {
            if (System.IO.Directory.Exists(CustomDirectory))
            {
                foreach (var file in System.IO.Directory.GetFiles(CustomDirectory, "*.png").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    list.Add(new PointerStyle("custom-" + name.ToLowerInvariant(), name, Purple, StyleKind.Custom, file));
                }
            }
        }
        catch (Exception e)
        {
            Log.Write($"could not list custom hands: {e.Message}");
        }
        list.Add(new PointerStyle(LaserId, "Laser dot", Red, StyleKind.Laser, null));
        return list;
    }

    public static PointerStyle? Find(string id) =>
        All.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));

    public static PointerStyle Saved => Find(Settings.Current.Style) ?? Find(DefaultId) ?? All[0];

    public static IReadOnlyList<PointerStyle> Pinned
    {
        get
        {
            var pinned = Settings.Current.Pinned.Select(Find).OfType<PointerStyle>().Distinct().ToList();
            if (pinned.Count == 0)
            {
                pinned = DefaultPinned.Select(Find).OfType<PointerStyle>().ToList();
                if (pinned.All(s => s.IsLaser))
                {
                    pinned.Insert(0, All[0]); // the hand art wasn't fetched: at least the drawn hand
                }
            }
            return pinned;
        }
    }
}
