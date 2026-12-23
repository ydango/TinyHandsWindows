using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace TinyHands;

/// A hand-on-a-stick picture, ready to draw: loads it, keeps what <see cref="HandMeasurer"/> found in it,
/// and makes the scaled copy, the <see cref="HandShadow"/> and the thumbnail.
/// The picture is upright: fingertip at the top, the stick running down to a handle.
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

    /// Measures the picture, which the result then owns. Null if it doesn't show a hand on a stick.
    internal static HandAsset? Measure(Bitmap image) =>
        HandMeasurer.Measure(image) is { } found
            ? new HandAsset { Image = image, Shape = found.Shape, StickInCuff = found.StickInCuff }
            : null;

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
        _shadow = HandShadow.Draw(_display, pad);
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
