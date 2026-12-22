using System.Drawing.Imaging;

namespace TinyHands;

/// Draws a bamboo cane for the hand to sit on: a round, golden stem with fine grain running along
/// it and a raised joint every so often. Drawn pixel by pixel, since the look is all in the shading.
internal static class Bamboo
{
    // Distances along the cane are in cane widths, so it looks the same at any size.
    private const float FirstJoint = 2.2f, JointSpacing = 5.2f, SpacingVariation = 0.15f;
    private const float JointBulge = 0.11f, JointReach = 0.22f;
    private const float TopCurve = 0.10f; // the top end is slightly rounded, to sit in a round cuff

    private static readonly Color Dark = Color.FromArgb(128, 88, 38);
    private static readonly Color Middle = Color.FromArgb(212, 172, 98);
    private static readonly Color Light = Color.FromArgb(250, 232, 176);

    /// The bitmap's width for a cane `width` pixels wide: room for the joints and soft edges.
    private static int PictureWidth(float width) => (int)Math.Ceiling(width * (1 + JointBulge)) + 4;

    /// A cane hanging down from the top edge. The same width always gives the same cane, so a
    /// longer one only adds to the bottom.
    public static unsafe Bitmap Draw(float width, int length)
    {
        int w = PictureWidth(width);
        var bmp = new Bitmap(w, length, PixelFormat.Format32bppPArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, w, length), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        int section = 0;
        float above = FirstJoint - JointSpacing, below = FirstJoint; // the joints on either side of this row
        for (int y = 0; y < length; y++)
        {
            float along = (y + 0.5f) / width;
            while (along >= below)
            {
                section++;
                above = below;
                below += JointSpacing * (1 + SpacingVariation * (2 * Hash(section, 0) - 1));
            }
            float fromAbove = along - above, toBelow = below - along;
            float nearest = Math.Min(fromAbove, toBelow);
            float half = width / 2 * (0.95f + JointBulge * MathF.Exp(-MathF.Pow(nearest / JointReach, 2)));
            float joint = JointShade(fromAbove, toBelow);

            uint* row = (uint*)((byte*)data.Scan0 + (long)y * data.Stride);
            for (int x = 0; x < w; x++)
            {
                float fromCenter = x + 0.5f - w / 2f;
                float cover = Math.Clamp(half - Math.Abs(fromCenter) + 0.5f, 0, 1); // soft edges
                if (cover <= 0) continue;
                float across = Math.Clamp(fromCenter / half, -1, 1);
                float fromTop = along - TopCurve * (1 - MathF.Sqrt(1 - across * across));
                cover = Math.Min(cover, Math.Clamp(fromTop * width, 0, 1));
                if (cover <= 0) continue;
                float cuffShadow = 1 - 0.55f * MathF.Exp(-fromTop / 0.13f);
                float light = Roundness(across) * joint * cuffShadow * Grain(across, along, section);
                row[x] = Premultiplied(Shade(light), cover);
            }
        }
        bmp.UnlockBits(data);
        return bmp;
    }

    /// How a round stem catches light from the upper left: brightest left of centre, dark at the rims.
    private static float Roundness(float across)
    {
        float facing = MathF.Sqrt(Math.Max(0, 1 - across * across));
        return 0.22f + 0.62f * facing - 0.16f * across;
    }

    /// A joint: a dark groove with a pale ridge under it, and the stem shading off just above.
    private static float JointShade(float fromAbove, float toBelow)
    {
        float groove = Math.Min(fromAbove, toBelow);
        if (groove < 0.05f) return 0.5f;
        if (fromAbove < 0.2f) return 1.18f;
        return 1 - 0.22f * MathF.Exp(-toBelow / 0.35f);
    }

    /// Fibres: noise stretched a long way down the cane, with a few darker streaks.
    private static float Grain(float across, float along, int section)
    {
        float around = MathF.Asin(across) * 5 + section * 17; // fibres bunch up towards the rims, as on a real cylinder
        float broad = Noise(around, along * 0.35f) - 0.5f;
        float fine = Noise(around * 2.6f, along * 0.7f + 40) - 0.5f;
        float streak = Math.Max(0, Noise(around * 1.7f, along * 0.25f + 90) - 0.68f);
        float tint = Hash(section, 1) - 0.5f; // each section is a slightly different shade
        return 1 + 0.20f * broad + 0.22f * fine - 0.9f * streak + 0.08f * tint;
    }

    private static Color Shade(float light)
    {
        light = Math.Clamp(light, 0, 1);
        return light < 0.5f ? Mix(Dark, Middle, light * 2) : Mix(Middle, Light, light * 2 - 1);
    }

    private static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    private static uint Premultiplied(Color c, float alpha) =>
        (uint)(255 * alpha) << 24 | (uint)(c.R * alpha) << 16 | (uint)(c.G * alpha) << 8 | (uint)(c.B * alpha);

    /// Smooth random values from 0 to 1 that change gradually with x and y.
    private static float Noise(float x, float y)
    {
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float fx = Smooth(x - x0), fy = Smooth(y - y0);
        float top = Hash(x0, y0) + (Hash(x0 + 1, y0) - Hash(x0, y0)) * fx;
        float bottom = Hash(x0, y0 + 1) + (Hash(x0 + 1, y0 + 1) - Hash(x0, y0 + 1)) * fx;
        return top + (bottom - top) * fy;
    }

    private static float Smooth(float t) => t * t * (3 - 2 * t);

    /// A random-looking number from 0 to 1, always the same for the same x and y.
    private static float Hash(int x, int y)
    {
        unchecked
        {
            uint h = (uint)x * 374761393u + (uint)y * 668265263u;
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
        }
    }
}
