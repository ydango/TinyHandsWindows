using System.Drawing.Imaging;
using static TinyHands.Tests.Desktop;

namespace TinyHands.Tests;

/// Custom hands whose picture changes while TinyHands runs.
public class ReloadTests : AppFolderTests
{
    private static string Picture => Path.Combine(PointerStyles.CustomDirectory, "mine.png");

    [TearDown]
    public void ForgetTheseHands()
    {
        if (Directory.Exists(PointerStyles.CustomDirectory)) Directory.Delete(PointerStyles.CustomDirectory, recursive: true);
        PointerStyles.Reload();
        Thumbnails.Forget();
    }

    /// A plain hand on a stick with a handle.
    internal static void SaveHand(string path, Color color)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var picture = new Bitmap(200, 800, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(picture);
        using var brush = new SolidBrush(color);
        g.FillRectangle(brush, 40, 10, 120, 200);
        g.FillRectangle(brush, 90, 200, 20, 450);
        g.FillRectangle(brush, 60, 640, 80, 150);
        picture.Save(path, ImageFormat.Png);
    }

    [Test]
    public void A_changed_picture_gets_a_new_thumbnail_after_a_reload()
    {
        var made = new System.Collections.Concurrent.ConcurrentQueue<Color>();
        void OnReady(string id, Bitmap thumbnail)
        {
            if (id == "custom-mine") made.Enqueue(thumbnail.GetPixel(32, 32));
        }
        Thumbnails.Ready += OnReady;
        try
        {
            SaveHand(Picture, Color.Red);
            PointerStyles.Reload();
            Thumbnails.Request("custom-mine");
            Eventually(() => made.Count == 1, "the first thumbnail");

            SaveHand(Picture, Color.Blue);
            PointerStyles.Reload();
            Thumbnails.Forget();
            Thumbnails.Request("custom-mine");
            Eventually(() => made.Count == 2, "a new thumbnail");
            Assert.That(made.Select(c => c.ToArgb()), Is.EqualTo(new[] { Color.Red.ToArgb(), Color.Blue.ToArgb() }));
        }
        finally
        {
            Thumbnails.Ready -= OnReady;
        }
    }
}
