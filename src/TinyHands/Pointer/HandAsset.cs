using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace TinyHands;

/// A hand-on-a-stick picture plus the landmarks measured from its alpha channel.
/// The picture is upright: fingertip at the top, the stick running down to a handle.
/// All landmarks are fractions of the image height (y) or width (x).
internal sealed class HandAsset : IDisposable
{
    public required Bitmap Image { get; init; }
    public required HandShape Shape { get; init; }

    /// How far the stick shows above the wrist row, inside the cuff (fraction of the hand's height).
    public double StickInCuff { get; private init; }

    private Bitmap? _display;
    private Bitmap? _shadow;
    private int _displayHeight;

    public static HandAsset? Load(PointerStyle style)
    {
        try
        {
            Bitmap? bmp = style.Id == PointerStyles.ClassicId
                ? ClassicHand.Render()
                : style.ImagePath != null && File.Exists(style.ImagePath) ? ToPArgb(style.ImagePath) : null;
            if (bmp == null)
            {
                return null;
            }
            var asset = Measure(bmp);
            if (asset == null)
            {
                Log.Write($"could not find a hand on a stick in {style.Id}");
                bmp.Dispose();
            }
            return asset;
        }
        catch (Exception e)
        {
            Log.Write($"could not load {style.Id}: {e.Message}");
            return null;
        }
    }

    // Pictures bigger than this are refused rather than decoded, so a stray huge file in the
    // custom hands folder can't exhaust memory. The TinyHands hands are well under it.
    private const long MaxFileBytes = 40L * 1024 * 1024;
    private const int MaxSide = 8192;
    private const long MaxPixels = 40_000_000;

    /// The bytes every PNG file starts with.
    private static ReadOnlySpan<byte> PngSignature => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    private static Bitmap? ToPArgb(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxFileBytes)
        {
            Log.Write($"skipped {Path.GetFileName(path)}: file is over {MaxFileBytes / 1024 / 1024} MB");
            return null;
        }
        // Windows would open other kinds of picture too, whatever the file is called. One of them, a metafile,
        // can hold a far bigger picture than its own size says, which would get past the size check below.
        Span<byte> start = stackalloc byte[PngSignature.Length];
        if (stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) < start.Length || !start.SequenceEqual(PngSignature))
        {
            Log.Write($"skipped {Path.GetFileName(path)}: not a PNG picture");
            return null;
        }
        stream.Position = 0;
        // Reads the header only; the pixels are decoded below, after the size check.
        using var header = System.Drawing.Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: false);
        if (header.Width > MaxSide || header.Height > MaxSide || (long)header.Width * header.Height > MaxPixels)
        {
            Log.Write($"skipped {Path.GetFileName(path)}: {header.Width}x{header.Height} is too large");
            return null;
        }
        using var src = new Bitmap(header);
        var bmp = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height));
        return bmp;
    }

    /// Finds the landmarks from the picture's transparency, row by row, top to bottom:
    /// <list type="number">
    /// <item>The first solid row is the fingertip.</item>
    /// <item>The widest row in the top 45% is the fist; the first row over 60% of that width is where the fist starts.</item>
    /// <item>Below that, the first row under 35% of the fist's width is the wrist: the stick has begun.</item>
    /// <item>Further down, the first row more than 1.8 times the stick's width is the handle.</item>
    /// </list>
    /// Returns null if the picture doesn't have that shape.
    internal static unsafe HandAsset? Measure(Bitmap image)
    {
        int w = image.Width, h = image.Height;
        var counts = new int[h];
        var lo = new int[h];
        var hi = new int[h];
        var data = image.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (int y = 0; y < h; y++)
            {
                byte* row = (byte*)data.Scan0 + (long)y * data.Stride;
                int n = 0, l = -1, r = -1;
                for (int x = 0; x < w; x++)
                {
                    if (row[x * 4 + 3] > 128)
                    {
                        n++;
                        if (l < 0) l = x;
                        r = x;
                    }
                }
                counts[y] = n;
                lo[y] = l;
                hi[y] = r;
            }
        }
        finally
        {
            image.UnlockBits(data);
        }

        double Center(int y) => lo[y] < 0 ? 0.5 : (lo[y] + hi[y]) / 2.0 / w;

        int top = Array.FindIndex(counts, c => c > 0);
        if (top < 0)
        {
            return null;
        }
        int searchEnd = Math.Min(h, top + (int)(0.45 * h));
        int maxW = 0;
        for (int y = top; y < searchEnd; y++) maxW = Math.Max(maxW, counts[y]);
        if (maxW == 0)
        {
            return null;
        }
        int fist = -1;
        for (int y = top; y < h; y++) if (counts[y] > 0.6 * maxW) { fist = y; break; }
        if (fist < 0) return null;
        int wrist = -1;
        for (int y = fist; y < h; y++) if (counts[y] < 0.35 * maxW) { wrist = y; break; }
        if (wrist < 0) return null;

        int stickW = counts[Math.Min(h - 1, wrist + h / 50)];
        int lastRow = Array.FindLastIndex(counts, c => c > 0);
        if (lastRow < 0) lastRow = h - 1;
        int from = Math.Min(h - 1, wrist + h / 33);
        int stickEnd = lastRow;
        for (int y = from; y < h; y++) if (counts[y] > 1.8 * stickW) { stickEnd = y; break; }

        // The leftmost and rightmost solid columns over rows [from, to).
        (int min, int max) Extent(int from, int to)
        {
            int min = w, max = 0;
            for (int y = from; y < to; y++)
            {
                if (lo[y] >= 0)
                {
                    min = Math.Min(min, lo[y]);
                    max = Math.Max(max, hi[y]);
                }
            }
            return (min, max);
        }
        var (handMin, handMax) = Extent(top, wrist);
        var (stickMin, stickMax) = Extent(wrist, stickEnd);
        if (stickMin > stickMax)
        {
            stickMin = 0;
            stickMax = w - 1;
        }

        double fh = h, fw = w;
        return new HandAsset
        {
            Image = image,
            StickInCuff = MeasureStickInCuff(image, top, wrist),
            Shape = new HandShape(
                Aspect: w / fh,
                HandTop: Math.Max(0, top - 0.004 * fh) / fh,
                Tip: top / fh,
                Wrist: wrist / fh,
                StickEnd: stickEnd / fh,
                TipX: Center(Math.Min(h - 1, top + h / 200)),
                StickX: Center((wrist + stickEnd) / 2),
                HandMinX: handMin / fw,
                HandMaxX: handMax / fw,
                StickMinX: stickMin / fw,
                StickMaxX: (stickMax + 1) / fw),
        };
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

    /// The picture scaled for drawing at about `heightPx` pixels tall, and its blurred shadow.
    /// Scaling once per size keeps every frame's draw cheap. Heights snap to 64px steps.
    public (Bitmap image, Bitmap shadow, int pad) Display(double heightPx)
    {
        const int step = 64;
        int needed = ((int)Math.Ceiling(heightPx) + step - 1) / step * step;
        int height = needed >= Image.Height * 9 / 10 ? Image.Height : Math.Max(step, needed);
        int pad = ShadowPad(height);
        if (_display != null && _shadow != null && height == _displayHeight)
        {
            return (_display, _shadow, pad);
        }
        _display?.Dispose();
        _shadow?.Dispose();
        _displayHeight = height;
        _display = height == Image.Height ? (Bitmap)Image.Clone() : Resize(Image, height);
        _shadow = MakeShadow(_display, pad);
        return (_display, _shadow, pad);
    }

    private static int ShadowPad(int height) => Math.Max(4, height / 60);

    private static Bitmap Resize(Bitmap src, int height)
    {
        int width = Math.Max(1, (int)Math.Round(src.Width * (double)height / src.Height));
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using var attrs = new ImageAttributes();
        attrs.SetWrapMode(WrapMode.TileFlipXY);
        g.DrawImage(src, new Rectangle(0, 0, width, height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, attrs);
        return bmp;
    }

    /// A soft black silhouette, padded by `pad` on every side so the blur has room.
    private static unsafe Bitmap MakeShadow(Bitmap src, int pad)
    {
        int w = src.Width + pad * 2, h = src.Height + pad * 2;
        var alpha = new float[w * h];
        var data = src.LockBits(new Rectangle(0, 0, src.Width, src.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (int y = 0; y < src.Height; y++)
            {
                byte* row = (byte*)data.Scan0 + (long)y * data.Stride;
                for (int x = 0; x < src.Width; x++)
                {
                    alpha[(y + pad) * w + x + pad] = row[x * 4 + 3] / 255f;
                }
            }
        }
        finally
        {
            src.UnlockBits(data);
        }

        int r = Math.Max(1, pad / 3);
        var tmp = new float[w * h];
        for (int pass = 0; pass < 3; pass++)
        {
            BoxBlur(alpha, tmp, w, h, r, horizontal: true);
            BoxBlur(tmp, alpha, w, h, r, horizontal: false);
        }

        var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        var outData = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (int y = 0; y < h; y++)
            {
                uint* row = (uint*)((byte*)outData.Scan0 + (long)y * outData.Stride);
                for (int x = 0; x < w; x++)
                {
                    uint a = (uint)Math.Clamp(alpha[y * w + x] * Tuning.ShadowOpacity * 255f, 0, 255);
                    row[x] = a << 24; // premultiplied black
                }
            }
        }
        finally
        {
            bmp.UnlockBits(outData);
        }
        return bmp;
    }

    private static void BoxBlur(float[] src, float[] dst, int w, int h, int r, bool horizontal)
    {
        int lines = horizontal ? h : w;
        int len = horizontal ? w : h;
        float inv = 1f / (2 * r + 1);
        for (int line = 0; line < lines; line++)
        {
            int Idx(int i) => horizontal ? line * w + i : i * w + line;
            float sum = 0;
            for (int i = -r; i <= r; i++)
            {
                sum += src[Idx(Math.Clamp(i, 0, len - 1))] * (i < 0 || i >= len ? 0 : 1);
            }
            for (int i = 0; i < len; i++)
            {
                dst[Idx(i)] = sum * inv;
                int add = i + r + 1, sub = i - r;
                if (add < len) sum += src[Idx(add)];
                if (sub >= 0) sum -= src[Idx(sub)];
            }
        }
    }

    /// A square picture of just the hand, for the toolbar and menus.
    public Bitmap Thumbnail(int px)
    {
        var s = Shape;
        double w = Image.Width, h = Image.Height;
        double handW = (s.HandMaxX - s.HandMinX) * w;
        double handH = (s.Wrist - s.HandTop) * h;
        double side = Math.Max(handW, handH) * 1.06;
        double cx = (s.HandMinX + s.HandMaxX) / 2 * w;
        double cy = (s.HandTop + s.Wrist) / 2 * h;
        var rect = new RectangleF((float)(cx - side / 2), (float)(cy - side / 2), (float)side, (float)side);
        var bmp = new Bitmap(px, px, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(Image, new RectangleF(0, 0, px, px), rect, GraphicsUnit.Pixel);
        return bmp;
    }

    public void Dispose()
    {
        Image.Dispose();
        _display?.Dispose();
        _shadow?.Dispose();
    }
}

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
