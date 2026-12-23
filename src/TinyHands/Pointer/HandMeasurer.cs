using System.Drawing.Imaging;

namespace TinyHands;

/// Finds the fingertip, the wrist and the stick in a picture of a hand on a stick, so that any such
/// picture can be used without describing it. It goes by the picture's transparency, row by row from the top:
/// <list type="number">
/// <item>The first solid row is the fingertip.</item>
/// <item>The widest row in the top 45% is the fist; the first row over 60% of that width is where the fist starts.</item>
/// <item>Below that, the first row under 35% of the fist's width is the wrist: the stick has begun.</item>
/// <item>Further down, the first row more than 1.8 times the stick's width is the handle.</item>
/// </list>
internal static class HandMeasurer
{
    /// One row of the picture: how many pixels are solid, and the first and last of them (-1 if there are none).
    private readonly record struct Row(int Solid, int Left, int Right);

    /// The rows where the parts of the picture begin.
    private readonly record struct Landmarks(int Tip, int Wrist, int StickEnd);

    /// Returns the picture's shape, and how far the stick shows above the wrist row, inside the cuff (a fraction
    /// of the hand's height). Null if the picture isn't a hand on a stick.
    public static (HandShape Shape, double StickInCuff)? Measure(Bitmap image)
    {
        var rows = ReadRows(image);
        if (FindLandmarks(rows) is not { } found)
        {
            return null;
        }
        return (ShapeOf(rows, image.Width, found), MeasureStickInCuff(image, found.Tip, found.Wrist));
    }

    private static unsafe Row[] ReadRows(Bitmap image)
    {
        int width = image.Width, height = image.Height;
        var rows = new Row[height];
        var data = image.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (int y = 0; y < height; y++)
            {
                byte* pixels = (byte*)data.Scan0 + (long)y * data.Stride;
                int solid = 0, left = -1, right = -1;
                for (int x = 0; x < width; x++)
                {
                    if (pixels[x * 4 + 3] > 128) // the alpha byte
                    {
                        solid++;
                        if (left < 0) left = x;
                        right = x;
                    }
                }
                rows[y] = new Row(solid, left, right);
            }
        }
        finally
        {
            image.UnlockBits(data);
        }
        return rows;
    }

    private static Landmarks? FindLandmarks(Row[] rows)
    {
        int height = rows.Length;
        int tip = Array.FindIndex(rows, r => r.Solid > 0);
        if (tip < 0)
        {
            return null; // empty
        }
        int topPart = Math.Min(height, tip + (int)(0.45 * height));
        int fistWidth = rows[tip..topPart].Select(r => r.Solid).DefaultIfEmpty().Max();
        if (fistWidth == 0)
        {
            return null; // too small to tell
        }
        int fist = Array.FindIndex(rows, tip, r => r.Solid > 0.6 * fistWidth);
        int wrist = Array.FindIndex(rows, fist, r => r.Solid < 0.35 * fistWidth);
        if (wrist < 0)
        {
            return null; // it never narrows to a stick
        }

        // Measured a little below the wrist, where the cuff can't get in the way.
        int stickWidth = rows[Math.Min(height - 1, wrist + height / 50)].Solid;
        int stickEnd = Array.FindIndex(rows, Math.Min(height - 1, wrist + height / 33), r => r.Solid > 1.8 * stickWidth);
        if (stickEnd < 0)
        {
            stickEnd = Array.FindLastIndex(rows, r => r.Solid > 0); // no handle: the stick runs to the end
        }
        return new Landmarks(tip, wrist, stickEnd);
    }

    /// Turns the rows found into fractions of the picture's height and width.
    private static HandShape ShapeOf(Row[] rows, int pixelWidth, Landmarks found)
    {
        var (tip, wrist, stickEnd) = found;
        var hand = Extent(rows[tip..wrist], pixelWidth);
        var stick = Extent(rows[wrist..Math.Max(wrist, stickEnd)], pixelWidth);
        if (stick.Left > stick.Right)
        {
            stick = (0, pixelWidth - 1); // nothing solid there
        }

        double height = rows.Length, width = pixelWidth;
        double Center(int y) => rows[y].Left < 0 ? 0.5 : (rows[y].Left + rows[y].Right) / 2.0 / width;
        return new HandShape(
            Aspect: width / height,
            HandTop: Math.Max(0, tip - 0.004 * height) / height,
            Tip: tip / height,
            Wrist: wrist / height,
            StickEnd: stickEnd / height,
            TipX: Center(Math.Min(rows.Length - 1, tip + rows.Length / 200)),
            StickX: Center((wrist + stickEnd) / 2),
            HandMinX: hand.Left / width,
            HandMaxX: hand.Right / width,
            StickMinX: stick.Left / width,
            StickMaxX: (stick.Right + 1) / width);
    }

    /// The leftmost and rightmost solid columns in these rows. Left is more than Right if there are none.
    private static (int Left, int Right) Extent(Row[] rows, int width)
    {
        int left = width, right = 0;
        foreach (var row in rows)
        {
            if (row.Left < 0) continue;
            left = Math.Min(left, row.Left);
            right = Math.Max(right, row.Right);
        }
        return (left, right);
    }

    /// Follows each of the stick's columns up from the wrist to the sudden change of colour where it
    /// meets the cuff. Compares pixels a short step apart, not with the stick's colour further down,
    /// because the stick also darkens gradually in the cuff's shadow. Takes the middle result, since
    /// highlights and reflections throw some columns off.
    private static double MeasureStickInCuff(Bitmap image, int handTop, int wrist)
    {
        int handHeight = wrist - handTop;
        int step = Math.Max(1, handHeight / 100);
        int below = Math.Min(image.Height - 1, wrist + image.Height / 50);
        int highest = Math.Max(0, wrist - (int)(MaxStickInCuff * handHeight));
        var heights = new List<int>();
        for (int x = 0; x < image.Width; x++)
        {
            if (image.GetPixel(x, below).A < 128) continue; // not a stick column
            int y = Math.Min(image.Height - 1 - step, wrist);
            while (y > highest && Difference(image.GetPixel(x, y), image.GetPixel(x, y + step)) < 80) y--;
            heights.Add(y > highest ? wrist - y : 0); // no edge at all: the hand and stick look alike
        }
        heights.Sort();
        return heights.Count == 0 || handHeight <= 0 ? 0 : (double)heights[heights.Count / 2] / handHeight;
    }

    private const double MaxStickInCuff = 0.12; // no cuff in the TinyHands set is deeper

    private static int Difference(Color a, Color b) =>
        Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
}
