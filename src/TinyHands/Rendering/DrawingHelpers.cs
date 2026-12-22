using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace TinyHands;

internal static class Shapes
{
    /// A rectangle with rounded corners.
    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// A pen with round ends and joins, for strokes that should look hand-drawn.
    public static Pen RoundPen(Color color, float width) =>
        new(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
}

internal static class Fonts
{
    /// The Windows icon font: Segoe Fluent Icons on Windows 11, Segoe MDL2 Assets on Windows 10.
    public static readonly string Icons =
        new InstalledFontCollection().Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
}

internal static class RectangleFExtensions
{
    /// Grows `area` to cover `more`. An empty rectangle means "nothing", not a point at the origin.
    public static void Include(this ref RectangleF area, RectangleF more)
    {
        if (more.IsEmpty) return;
        area = area.IsEmpty ? more : RectangleF.Union(area, more);
    }
}
