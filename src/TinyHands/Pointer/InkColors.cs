namespace TinyHands;

/// A colour a solid line can have. `Fixed` is null for the one that follows the pointer's own colour.
internal sealed record InkColor(string Id, string Title, Color? Fixed)
{
    public Color For(PointerStyle style) => Fixed ?? style.Ink;
}

/// The colours to choose from for solid lines. The highlighter is always yellow.
internal static class InkColors
{
    public const string DefaultId = "pointer";

    public static readonly IReadOnlyList<InkColor> All =
    [
        new(DefaultId, "Match the pointer", null),
        new("red", "Red", PointerStyles.Red),
        new("orange", "Orange", Color.FromArgb(255, 128, 0)),
        new("yellow", "Yellow", Color.FromArgb(255, 205, 0)),
        new("green", "Green", Color.FromArgb(22, 163, 74)),
        new("blue", "Blue", Color.FromArgb(37, 122, 240)),
        new("purple", "Purple", PointerStyles.Purple),
        new("white", "White", Color.White),
        new("black", "Black", Color.FromArgb(24, 24, 27)),
    ];

    public static InkColor? Find(string id) =>
        All.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

    /// The colour in the settings. One that isn't in the list (a hand-edited file) matches the pointer.
    public static InkColor Selected => Find(Settings.Current.InkColor) ?? All[0];
}
