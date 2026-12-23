using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TinyHands.Tests;

/// The invisible cursor. Whether it really replaces the system's is up to the end-to-end tests.
public class CursorHiderTests
{
    private const int Size = 32;
    private HCURSOR _cursor;

    [SetUp]
    public void CopyAsForWindows()
    {
        var blank = CursorHider.CreateBlank();
        _cursor = (HCURSOR)(IntPtr)PInvoke.CopyIcon(blank); // Windows gets copies
        PInvoke.DestroyCursor(blank);
    }

    [TearDown]
    public void Destroy() => PInvoke.DestroyCursor(_cursor);

    [Test]
    public void The_blank_cursor_draws_nothing()
    {
        Assert.That(Desktop.IsVisible(_cursor), Is.False);
    }

    /// Video call apps read the cursor's pictures and draw it themselves. Zoom showed the old, two-colour one as a black square.
    [Test]
    public void Apps_that_read_the_blank_cursor_find_it_transparent()
    {
        Assert.That(GetIconInfo(_cursor, out var info), Is.True);
        try
        {
            Assert.That(info.hbmColor, Is.Not.Zero, "it is in full colour");
            var color = PixelsOf(info.hbmColor);
            Assert.That(color.Max(p => p >> 24), Is.EqualTo(1), "it has transparency, and nothing that shows");
            Assert.That(color.Select(p => p & 0xFFFFFF), Is.All.Zero, "no colour where the opacity is ignored");
            Assert.That(PixelsOf(info.hbmMask).Select(p => p & 0xFFFFFF), Is.All.EqualTo(0xFFFFFF), "the mask hides all of it");
        }
        finally
        {
            DeleteObject(info.hbmColor);
            DeleteObject(info.hbmMask);
        }
    }

    private static uint[] PixelsOf(IntPtr bitmap)
    {
        var header = new BITMAPINFOHEADER { biSize = 40, biWidth = Size, biHeight = -Size, biPlanes = 1, biBitCount = 32 };
        var pixels = new uint[Size * Size];
        using var g = Graphics.FromHwnd(IntPtr.Zero);
        var dc = g.GetHdc();
        int rows = GetDIBits(dc, bitmap, 0, Size, pixels, ref header, 0);
        g.ReleaseHdc(dc);
        Assert.That(rows, Is.EqualTo(Size));
        return pixels;
    }

    [StructLayout(LayoutKind.Sequential)] private struct IconInfo { public int fIcon, xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant, colors0, colors1; }

    [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr icon, out IconInfo info);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, uint[] bits, ref BITMAPINFOHEADER info, uint usage);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
}
