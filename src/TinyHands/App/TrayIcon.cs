using System.Drawing.Drawing2D;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TinyHands;

/// The notification-area icon: a pointing hand that matches a light or dark taskbar, and turns into
/// a purple badge while the pointer is on.
internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private IntPtr _handle;

    public TrayIcon(ContextMenuStrip menu, Action onLeftClick)
    {
        _icon = new NotifyIcon { Text = "TinyHands", ContextMenuStrip = menu, Visible = true };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) onLeftClick();
        };
        Show(false);
    }

    public void Show(bool on)
    {
        using var bmp = Draw(on, TaskbarIsLight(), SystemInformation.SmallIconSize.Width);
        var old = _handle;
        _handle = bmp.GetHicon();
        _icon.Icon = Icon.FromHandle(_handle);
        _icon.Text = on ? "TinyHands — on" : "TinyHands — off";
        if (old != IntPtr.Zero) PInvoke.DestroyIcon((HICON)old); // Icon.FromHandle doesn't own the handle
    }

    public void Notify(string title, string text, ToolTipIcon kind = ToolTipIcon.None, int ms = 5000) =>
        _icon.ShowBalloonTip(ms, title, text, kind);

    /// Draws the icon at the size the taskbar shows it, so nothing is lost to scaling.
    internal static Bitmap Draw(bool on, bool lightTaskbar, int size)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.ScaleTransform(size / Grid, size / Grid);
        var color = lightTaskbar && !on ? Color.FromArgb(28, 28, 30) : Color.White;
        if (on)
        {
            using var badge = new SolidBrush(PointerStyles.Purple);
            using var shape = Shapes.RoundedRect(new RectangleF(0, 0, Grid, Grid), 3.5f);
            g.FillPath(badge, shape);
            g.TranslateTransform(1.5f, 1.5f);
            g.ScaleTransform(13 / Grid, 13 / Grid);
        }
        using var brush = new SolidBrush(color);
        using var hand = PointingHand();
        g.FillPath(brush, hand);
        return bmp;
    }

    private const float Grid = 16; // the smallest tray icon is 16 pixels; whole numbers below stay sharp there

    /// A solid hand pointing up, filling the icon from top to bottom. Solid because outlines turn
    /// to mush at 16 pixels.
    private static GraphicsPath PointingHand()
    {
        var hand = new GraphicsPath(FillMode.Winding); // overlapping parts join instead of cancelling out
        void Part(float left, float top, float right, float bottom, float radius)
        {
            using var part = Shapes.RoundedRect(RectangleF.FromLTRB(left, top, right, bottom), radius);
            hand.AddPath(part, connect: false);
        }
        Part(5, 0, 8, 12, 1.5f);     // index finger
        Part(9, 5, 11, 12, 0.9f);    // curled fingers, a pixel apart
        Part(12, 5, 14, 12, 0.9f);
        Part(5, 8, 14, 13, 1.5f);    // palm
        Part(6, 14, 13, 16, 0.7f);   // cuff
        using var thumb = new GraphicsPath();
        thumb.AddLine(3.2f, 7.8f, 6.8f, 11.2f);
        using var width = Shapes.RoundPen(Color.Black, 2.4f);
        thumb.Widen(width);
        hand.AddPath(thumb, connect: false);
        return hand;
    }

    private static bool TaskbarIsLight() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "SystemUsesLightTheme", 0) is int v && v == 1;

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        if (_handle != IntPtr.Zero) PInvoke.DestroyIcon((HICON)_handle);
    }
}
