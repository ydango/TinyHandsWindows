using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TinyHand;

/// The notification-area icon: a pointing-hand glyph that turns into a purple badge while the
/// pointer is on, and matches a light or dark taskbar.
internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private IntPtr _handle;

    public TrayIcon(ContextMenuStrip menu, Action onLeftClick)
    {
        _icon = new NotifyIcon { Text = "TinyHand", ContextMenuStrip = menu, Visible = true };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) onLeftClick();
        };
        Show(false);
    }

    public void Show(bool on)
    {
        using var bmp = Draw(on);
        var old = _handle;
        _handle = bmp.GetHicon();
        _icon.Icon = Icon.FromHandle(_handle);
        _icon.Text = on ? "TinyHand — on" : "TinyHand — off";
        if (old != IntPtr.Zero) PInvoke.DestroyIcon((HICON)old); // Icon.FromHandle doesn't own the handle
    }

    public void Notify(string title, string text, ToolTipIcon kind = ToolTipIcon.None, int ms = 5000) =>
        _icon.ShowBalloonTip(ms, title, text, kind);

    private static Bitmap Draw(bool on)
    {
        var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var fg = TaskbarIsLight() ? Color.FromArgb(28, 28, 30) : Color.White;
        if (on)
        {
            using var badge = new SolidBrush(PointerStyles.Purple);
            g.FillEllipse(badge, 1, 1, 30, 30);
            fg = Color.White;
        }
        // Segoe Fluent Icons ships with Windows 11; Segoe MDL2 Assets is the Windows 10 equivalent.
        var family = new InstalledFontCollection().Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
        using var font = new Font(family, on ? 15 : 18, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(fg);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString("\uE7C9", font, brush, new RectangleF(0, 1, 32, 32), format); // TouchPointer: a pointing hand
        return bmp;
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
