using System.Drawing.Imaging;

namespace TinyHands;

/// Draws the soft shadow behind a hand: the picture's outline in black, blurred.
internal static class HandShadow
{
    /// Three box blurs in a row look like a smooth (Gaussian) one, and are much quicker.
    private const int Passes = 3;

    /// The shadow of a picture, with `pad` more pixels on every side so the blur has room.
    public static Bitmap Draw(Bitmap picture, int pad)
    {
        int width = picture.Width + pad * 2, height = picture.Height + pad * 2;
        var alpha = ReadAlpha(picture, pad, width, height);
        var blurred = new float[width * height];
        int radius = Math.Max(1, pad / 3);
        for (int pass = 0; pass < Passes; pass++)
        {
            BoxBlur(alpha, blurred, width, height, radius, horizontal: true);
            BoxBlur(blurred, alpha, width, height, radius, horizontal: false);
        }
        return ToBlackPicture(alpha, width, height);
    }

    /// How solid each pixel is, from 0 to 1, row by row, with an empty border of `pad` pixels.
    private static unsafe float[] ReadAlpha(Bitmap picture, int pad, int width, int height)
    {
        var alpha = new float[width * height];
        var data = picture.LockBits(new Rectangle(0, 0, picture.Width, picture.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (int y = 0; y < picture.Height; y++)
            {
                byte* row = (byte*)data.Scan0 + (long)y * data.Stride;
                for (int x = 0; x < picture.Width; x++)
                {
                    alpha[(y + pad) * width + x + pad] = row[x * 4 + 3] / 255f;
                }
            }
        }
        finally
        {
            picture.UnlockBits(data);
        }
        return alpha;
    }

    private static unsafe Bitmap ToBlackPicture(float[] alpha, int width, int height)
    {
        var picture = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        var data = picture.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (int y = 0; y < height; y++)
            {
                uint* row = (uint*)((byte*)data.Scan0 + (long)y * data.Stride);
                for (int x = 0; x < width; x++)
                {
                    uint a = (uint)Math.Clamp(alpha[y * width + x] * Tuning.ShadowOpacity * 255f, 0, 255);
                    row[x] = a << 24; // premultiplied black
                }
            }
        }
        finally
        {
            picture.UnlockBits(data);
        }
        return picture;
    }

    /// Sets each pixel to the average of its neighbours up to `r` away in one direction. Outside the picture counts as empty.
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
}
