using System.Drawing.Imaging;

namespace TinyHands.Tests;

public class HandAssetTests : TempFolderTests
{
    /// A simple hand on a stick: a finger, a fist, a thin stick and a wide handle.
    private static Bitmap Puppet(int fingerX = 90)
    {
        var bmp = new Bitmap(200, 1000, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.FillRectangle(Brushes.Black, fingerX, 100, 20, 100); // finger: rows 100-199
        g.FillRectangle(Brushes.Black, 40, 200, 120, 200);     // fist:   rows 200-399, x 40-159
        g.FillRectangle(Brushes.Black, 95, 400, 10, 400);      // stick:    rows 400-799, x 95-104
        g.FillRectangle(Brushes.Black, 80, 800, 40, 190);      // handle: rows 800-989
        return bmp;
    }

    private static PointerStyle Custom(string path) => new("custom-test", "Test", Color.Red, StyleKind.Custom, path);

    [Test]
    public void Measures_the_landmarks_of_a_hand_on_a_stick()
    {
        using var a = HandAsset.Measure(Puppet())!;
        Assert.Multiple(() =>
        {
            Assert.That(a.Shape.Aspect, Is.EqualTo(0.2).Within(1e-6));
            Assert.That(a.Shape.Tip, Is.EqualTo(0.10).Within(0.001));
            Assert.That(a.Shape.Wrist, Is.EqualTo(0.40).Within(0.001));
            Assert.That(a.Shape.StickEnd, Is.EqualTo(0.80).Within(0.001));
            Assert.That(a.Shape.HandTop, Is.LessThanOrEqualTo(a.Shape.Tip));
            Assert.That(a.Shape.TipX, Is.EqualTo(0.4975).Within(0.001));
            Assert.That(a.Shape.StickX, Is.EqualTo(0.4975).Within(0.001));
            Assert.That(a.Shape.HandMinX, Is.EqualTo(0.20).Within(0.001));
            Assert.That(a.Shape.HandMaxX, Is.EqualTo(0.795).Within(0.001));
            Assert.That(a.Shape.StickMinX, Is.EqualTo(0.475).Within(0.001));
            Assert.That(a.Shape.StickMaxX, Is.EqualTo(0.525).Within(0.001));
        });
    }

    [Test]
    public void Finds_a_fingertip_that_is_off_centre()
    {
        using var a = HandAsset.Measure(Puppet(fingerX: 50))!;
        Assert.That(a.Shape.TipX, Is.EqualTo(59.5 / 200).Within(0.001));
        Assert.That(a.Shape.StickX, Is.EqualTo(0.4975).Within(0.001));
    }

    [Test]
    public void An_empty_picture_is_not_a_hand()
    {
        using var empty = new Bitmap(100, 400, PixelFormat.Format32bppPArgb);
        Assert.That(HandAsset.Measure(empty), Is.Null);
    }

    [Test]
    public void The_built_in_classic_hand_loads_and_measures_sensibly()
    {
        using var a = HandAsset.Load(PointerStyles.Find(PointerStyles.ClassicId)!);
        Assert.That(a, Is.Not.Null);
        Assert.That(a!.Shape.Tip, Is.InRange(0, 0.1));
        Assert.That(a.Shape.Wrist, Is.InRange(a.Shape.Tip + 0.1, 0.6));
        Assert.That(a.Shape.StickEnd, Is.InRange(a.Shape.Wrist, 1));
        Assert.That(a.Shape.StickMinX, Is.InRange(0, a.Shape.StickX));
        Assert.That(a.Shape.StickMaxX, Is.InRange(a.Shape.StickX, 1));
    }

    /// They are holes in the original picture, and looked black over a dark window. The script that fetches it fills them.
    [Test]
    public void The_plush_hand_has_no_holes_for_stitches()
    {
        if (PointerStyles.Find("plush") is not { ImagePath: not null } plush)
        {
            Assert.Ignore("hand pictures not fetched; run scripts/fetch-assets.ps1");
            return;
        }
        using var a = HandAsset.Load(plush);
        foreach (var stitch in new Point[] { new(312, 532), new(395, 640), new(366, 616), new(716, 617) })
        {
            Assert.That(a!.Image.GetPixel(stitch.X, stitch.Y).A, Is.EqualTo(255), $"{stitch}");
        }
    }

    [Test]
    public void Every_shipped_hand_picture_measures_as_a_hand()
    {
        var hands = PointerStyles.All.Where(s => s.Kind == StyleKind.Hand && s.ImagePath != null).ToList();
        if (hands.Count == 0) Assert.Ignore("hand pictures not fetched; run scripts/fetch-assets.ps1");
        Assert.Multiple(() =>
        {
            foreach (var style in hands)
            {
                using var a = HandAsset.Load(style);
                Assert.That(a, Is.Not.Null, $"{style.Id} did not load");
                if (a == null) continue;
                Assert.That(a.Shape.Tip < a.Shape.Wrist && a.Shape.Wrist < a.Shape.StickEnd, Is.True,
                    $"{style.Id}: tip {a.Shape.Tip:0.000} wrist {a.Shape.Wrist:0.000} stick end {a.Shape.StickEnd:0.000}");
            }
        });
    }

    [Test]
    public void A_custom_picture_loads()
    {
        var path = Path.Combine(Dir, "mine.png");
        using (var bmp = Puppet()) bmp.Save(path, ImageFormat.Png);
        using var a = HandAsset.Load(Custom(path));
        Assert.That(a, Is.Not.Null);
        Assert.That(a!.Shape.Tip, Is.EqualTo(0.10).Within(0.001));
    }

    [Test]
    public void A_corrupt_picture_is_skipped_without_crashing()
    {
        var path = Path.Combine(Dir, "broken.png");
        File.WriteAllBytes(path, new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 1, 2, 3, 4, 5 });
        Assert.That(HandAsset.Load(Custom(path)), Is.Null);
    }

    /// GDI+ opens these too, and a metafile can hold a picture far over the size limits.
    [Test]
    public void Only_a_real_png_is_opened([Values("Tiff", "Bmp", "Emf")] string kind)
    {
        var path = Path.Combine(Dir, "renamed.png");
        using var puppet = Puppet();
        if (kind == "Emf")
        {
            using var screen = Graphics.FromImage(puppet);
            using var metafile = new Metafile(path, screen.GetHdc(), new Rectangle(0, 0, puppet.Width, puppet.Height), MetafileFrameUnit.Pixel, EmfType.EmfPlusOnly);
            screen.ReleaseHdc();
            using var copy = Puppet();
            using var g = Graphics.FromImage(metafile);
            g.DrawImage(copy, 0, 0, copy.Width, copy.Height);
        }
        else
        {
            puppet.Save(path, kind == "Tiff" ? ImageFormat.Tiff : ImageFormat.Bmp);
        }
        Assert.That(HandAsset.Load(Custom(path)), Is.Null);
    }

    [Test]
    public void A_missing_picture_is_skipped()
    {
        Assert.That(HandAsset.Load(Custom(Path.Combine(Dir, "gone.png"))), Is.Null);
    }

    /// The puppet stretched to any size and saved. It is a proper hand, so only a limit can refuse it.
    private string SavePuppet(int w, int h)
    {
        var path = Path.Combine(Dir, "puppet.png");
        using var small = Puppet();
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            g.DrawImage(small, 0, 0, w, h);
        }
        bmp.Save(path, ImageFormat.Png);
        return path;
    }

    [TestCase(8193, 500, false, TestName = "Too wide")]
    [TestCase(200, 8193, false, TestName = "Too tall")]
    [TestCase(7000, 7000, false, TestName = "Each side fine, but 49 megapixels")]
    [TestCase(8192, 500, true, TestName = "As wide as allowed")]
    [TestCase(200, 8192, true, TestName = "As tall as allowed")]
    public void Pictures_that_are_too_large_are_refused(int w, int h, bool loads)
    {
        using var a = HandAsset.Load(Custom(SavePuppet(w, h)));
        Assert.That(a != null, Is.EqualTo(loads));
    }

    [TestCase(39, true)]
    [TestCase(41, false)]
    public void Files_over_40_MB_are_refused(int megabytes, bool loads)
    {
        var path = SavePuppet(200, 1000);
        using (var f = File.OpenWrite(path)) f.SetLength(megabytes * 1024L * 1024); // PNG readers ignore what follows the picture
        using var a = HandAsset.Load(Custom(path));
        Assert.That(a != null, Is.EqualTo(loads));
    }

    [Test]
    public void Display_sizes_snap_to_64_pixel_steps_and_are_cached()
    {
        using var a = HandAsset.Load(PointerStyles.Find(PointerStyles.ClassicId)!)!;
        var (image, _, _) = a.Display(130);
        Assert.That(image.Height % 64, Is.Zero);
        Assert.That(image.Height, Is.InRange(130, 130 + 64));
        Assert.That(a.Display(150).image, Is.SameAs(image), "same 64px step: reused");
        Assert.That(a.Display(300).image, Is.Not.SameAs(image));
    }

    /// A blue hand whose cuff ends at row 300, on a pale stick that shows for 20 rows inside the
    /// cuff and gets darker there, as in the cuff's shadow.
    [Test]
    public void The_stick_is_followed_into_the_cuff_even_where_it_darkens()
    {
        var picture = new Bitmap(200, 1000, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(picture))
        {
            g.FillRectangle(Brushes.DodgerBlue, 80, 10, 40, 100);  // finger
            g.FillRectangle(Brushes.DodgerBlue, 20, 100, 160, 200); // fist and cuff
            for (int y = 280; y < 990; y++)
            {
                int shade = Math.Min(220, 120 + (y - 280) * 2);
                using var stick = new SolidBrush(Color.FromArgb(shade, shade - 20, shade - 50));
                g.FillRectangle(stick, 85, y, 30, 1);
            }
        }
        using var asset = HandAsset.Measure(picture)!;
        double handHeight = 290; // rows 10 to 300
        Assert.That(asset.StickInCuff * handHeight, Is.EqualTo(20).Within(3));
    }

    [Test]
    public void A_shape_with_no_wrist_is_not_a_hand()
    {
        using var block = new Bitmap(200, 1000, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(block)) g.Clear(Color.Black);
        Assert.That(HandAsset.Measure(block), Is.Null);
    }

    [Test]
    public void A_stick_the_same_colour_as_the_hand_has_no_visible_end_in_the_cuff()
    {
        using var a = HandAsset.Measure(Puppet())!;
        Assert.That(a.StickInCuff, Is.Zero);
    }

    [Test]
    public void The_scaled_picture_keeps_its_proportions_and_is_never_enlarged()
    {
        using var a = HandAsset.Measure(Puppet())!; // 200 x 1000
        Assert.That(a.Display(500).image.Size, Is.EqualTo(new Size(102, 512)));
        Assert.That(a.Display(1).image.Height, Is.EqualTo(64));
        Assert.That(a.Display(5000).image.Size, Is.EqualTo(new Size(200, 1000)));
    }

    [Test]
    public void The_shadow_is_a_soft_faint_black_copy_of_the_hand()
    {
        using var a = HandAsset.Measure(Puppet())!;
        var (image, shadow, pad) = a.Display(1000);
        Assert.That(shadow.Size, Is.EqualTo(new Size(image.Width + 2 * pad, image.Height + 2 * pad)));

        int At(int x, int y) => shadow.GetPixel(x + pad, y + pad).A; // the fist is x 40-159, y 200-399
        int full = (int)(255 * Tuning.ShadowOpacity);
        Assert.Multiple(() =>
        {
            Assert.That(At(100, 300), Is.EqualTo(full).Within(2), "the middle of the fist");
            Assert.That(shadow.GetPixel(100 + pad, 300 + pad).R, Is.Zero, "black");
            Assert.That(At(40, 300), Is.EqualTo(full / 2).Within(6), "half as dark at the left edge");
            Assert.That(At(159, 300), Is.EqualTo(full / 2).Within(6), "and at the right edge");
            Assert.That(At(140, 200), Is.EqualTo(full / 2).Within(6), "and at the top edge");
            Assert.That(At(40 - pad - 2, 300), Is.Zero, "nothing further out than the padding");
            Assert.That(At(10, 100), Is.Zero);
        });
    }

    [Test]
    public void The_thumbnail_shows_the_whole_hand_in_the_middle()
    {
        using var a = HandAsset.Measure(Puppet())!; // the hand is 120 wide and 300 tall
        using var thumb = a.Thumbnail(100);
        bool Solid(int x, int y) => thumb.GetPixel(x, y).A > 128;
        var rows = Enumerable.Range(0, 100).Where(y => Enumerable.Range(0, 100).Any(x => Solid(x, y))).ToArray();
        var columns = Enumerable.Range(0, 100).Where(x => Enumerable.Range(0, 100).Any(y => Solid(x, y))).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(thumb.Size, Is.EqualTo(new Size(100, 100)));
            Assert.That(rows.First(), Is.InRange(2, 6), "a little room above the fingertip");
            Assert.That(columns.First(), Is.InRange(29, 34));
            Assert.That(columns.Last(), Is.InRange(66, 71));
            Assert.That(Solid(50, 90), Is.True, "the fist reaches almost to the bottom");
        });
    }
}
