using System.Drawing.Imaging;

namespace TinyHand.Tests;

public class HandAssetTests
{
    private string _dir = null!;

    [SetUp]
    public void MakeFolder() => _dir = Directory.CreateTempSubdirectory("tinyhand-tests-").FullName;

    [TearDown]
    public void RemoveFolder() => Directory.Delete(_dir, recursive: true);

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
            Assert.That(a.Aspect, Is.EqualTo(0.2).Within(1e-6));
            Assert.That(a.Tip, Is.EqualTo(0.10).Within(0.001));
            Assert.That(a.Wrist, Is.EqualTo(0.40).Within(0.001));
            Assert.That(a.StickEnd, Is.EqualTo(0.80).Within(0.001));
            Assert.That(a.HandTop, Is.LessThanOrEqualTo(a.Tip));
            Assert.That(a.TipX, Is.EqualTo(0.4975).Within(0.001));
            Assert.That(a.StickX, Is.EqualTo(0.4975).Within(0.001));
            Assert.That(a.HandMinX, Is.EqualTo(0.20).Within(0.001));
            Assert.That(a.HandMaxX, Is.EqualTo(0.795).Within(0.001));
            Assert.That(a.StickMinX, Is.EqualTo(0.475).Within(0.001));
            Assert.That(a.StickMaxX, Is.EqualTo(0.525).Within(0.001));
        });
    }

    [Test]
    public void Finds_a_fingertip_that_is_off_centre()
    {
        using var a = HandAsset.Measure(Puppet(fingerX: 50))!;
        Assert.That(a.TipX, Is.EqualTo(59.5 / 200).Within(0.001));
        Assert.That(a.StickX, Is.EqualTo(0.4975).Within(0.001));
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
        Assert.That(a!.Tip, Is.InRange(0, 0.1));
        Assert.That(a.Wrist, Is.InRange(a.Tip + 0.1, 0.6));
        Assert.That(a.StickEnd, Is.InRange(a.Wrist, 1));
        Assert.That(a.StickMinX, Is.InRange(0, a.StickX));
        Assert.That(a.StickMaxX, Is.InRange(a.StickX, 1));
    }

    [Test]
    public void Every_shipped_hand_picture_measures_as_a_hand()
    {
        var hands = PointerStyles.All.Where(s => s.Kind == StyleKind.Hand && s.ImagePath != null).ToList();
        if (hands.Count == 0) Assert.Ignore("hand pictures not fetched; run fetch-assets.ps1");
        Assert.Multiple(() =>
        {
            foreach (var style in hands)
            {
                using var a = HandAsset.Load(style);
                Assert.That(a, Is.Not.Null, $"{style.Id} did not load");
                if (a == null) continue;
                Assert.That(a.Tip < a.Wrist && a.Wrist < a.StickEnd, Is.True,
                    $"{style.Id}: tip {a.Tip:0.000} wrist {a.Wrist:0.000} stick end {a.StickEnd:0.000}");
            }
        });
    }

    [Test]
    public void A_custom_picture_loads()
    {
        var path = Path.Combine(_dir, "mine.png");
        using (var bmp = Puppet()) bmp.Save(path, ImageFormat.Png);
        using var a = HandAsset.Load(Custom(path));
        Assert.That(a, Is.Not.Null);
        Assert.That(a!.Tip, Is.EqualTo(0.10).Within(0.001));
    }

    [Test]
    public void A_corrupt_picture_is_skipped_without_crashing()
    {
        var path = Path.Combine(_dir, "broken.png");
        File.WriteAllBytes(path, new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 1, 2, 3, 4, 5 });
        Assert.That(HandAsset.Load(Custom(path)), Is.Null);
    }

    [Test]
    public void A_missing_picture_is_skipped()
    {
        Assert.That(HandAsset.Load(Custom(Path.Combine(_dir, "gone.png"))), Is.Null);
    }

    [TestCase(8300, 64, TestName = "Too wide")]
    [TestCase(64, 8300, TestName = "Too tall")]
    [TestCase(7000, 7000, TestName = "Each side fine, but 49 megapixels")]
    public void Pictures_that_are_too_large_are_refused(int w, int h)
    {
        var path = Path.Combine(_dir, "huge.png");
        using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb)) bmp.Save(path, ImageFormat.Png);
        Assert.That(HandAsset.Load(Custom(path)), Is.Null);
    }

    [Test]
    public void Files_over_40_MB_are_refused_before_being_opened()
    {
        var path = Path.Combine(_dir, "big.png");
        using (var f = File.Create(path)) f.SetLength(41L * 1024 * 1024);
        Assert.That(HandAsset.Load(Custom(path)), Is.Null);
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
}
