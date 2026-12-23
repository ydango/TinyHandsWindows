using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace TinyHands;

/// The hand that needs no downloaded art: a cartoon hand drawn with vectors.
internal static class ClassicHand
{
    public static Bitmap Render()
    {
        const int W = 400, H = 1600;
        var bmp = new Bitmap(W, H, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        var outline = Color.FromArgb(92, 58, 38);
        var skin = Color.FromArgb(255, 214, 170);
        var skinShade = Color.FromArgb(240, 180, 135);
        var cuff = PointerStyles.Purple;
        var wood = Color.FromArgb(196, 132, 74);
        var woodDark = Color.FromArgb(150, 94, 46);

        using var finger = Shapes.RoundedRect(new RectangleF(172, 24, 60, 250), 30);
        using var palm = Shapes.RoundedRect(new RectangleF(112, 218, 190, 200), 56);
        using var thumb = new GraphicsPath();
        thumb.AddEllipse(78, 262, 86, 120);
        using var cuffPath = Shapes.RoundedRect(new RectangleF(146, 398, 118, 76), 18);
        using var stick = Shapes.RoundedRect(new RectangleF(186, 460, 38, 960), 12);
        using var handle = Shapes.RoundedRect(new RectangleF(152, 1400, 106, 190), 34);

        // Outline pass first, so overlapping shapes read as one silhouette.
        using (var pen = new Pen(outline, 14) { LineJoin = LineJoin.Round })
        {
            foreach (var p in new[] { handle, stick, cuffPath, thumb, palm, finger })
            {
                g.DrawPath(pen, p);
            }
        }

        using (var b = new LinearGradientBrush(new Rectangle(150, 1400, 110, 190), woodDark, wood, LinearGradientMode.Horizontal))
            g.FillPath(b, handle);
        using (var b = new LinearGradientBrush(new Rectangle(184, 460, 42, 960), wood, woodDark, LinearGradientMode.Horizontal))
            g.FillPath(b, stick);
        using (var b = new SolidBrush(cuff)) g.FillPath(b, cuffPath);
        using (var b = new LinearGradientBrush(new Rectangle(110, 218, 194, 200), skin, skinShade, LinearGradientMode.Vertical))
            g.FillPath(b, palm);
        using (var b = new SolidBrush(skin))
        {
            g.FillPath(b, thumb);
            g.FillPath(b, finger);
        }

        using (var pen = new Pen(outline, 7) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            // curled fingers
            g.DrawArc(pen, 214, 262, 86, 52, 270, 180);
            g.DrawArc(pen, 214, 312, 86, 52, 270, 180);
            g.DrawArc(pen, 214, 362, 80, 44, 270, 160);
            // thumb crease and fingernail
            g.DrawArc(pen, 120, 300, 70, 60, 180, 120);
            g.DrawArc(pen, 186, 40, 32, 40, 200, 140);
        }
        // highlights
        using (var b = new SolidBrush(Color.FromArgb(110, 255, 255, 255)))
        {
            g.FillEllipse(b, 184, 70, 14, 120);
            g.FillEllipse(b, 196, 480, 8, 900);
        }
        return bmp;
    }
}
