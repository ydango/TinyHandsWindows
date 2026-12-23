namespace TinyHands;

/// How thick a solid line is, as a multiple of <see cref="Tuning.InkWidth"/>.
internal sealed record LineThickness(string Id, string Title, float Scale);

/// The thicknesses to choose from for solid lines. The highlighter always has the same width.
internal static class LineThicknesses
{
    public const string DefaultId = "medium";

    public static readonly IReadOnlyList<LineThickness> All =
    [
        new("thin", "Thin", 0.6f),
        new(DefaultId, "Medium", 1),
        new("thick", "Thick", 2),
    ];

    public static LineThickness? Find(string? id) =>
        All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
}
