using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TinyHands;

/// What the user chose under Accessibility in Windows Settings. Windows' own controls follow it by themselves; this is
/// for what TinyHands draws. Only the tests change these, to try each choice.
internal static class AccessibilitySettings
{
    /// A contrast theme is on: use only the theme's colours, <see cref="SystemColors"/>.
    public static Func<bool> HasContrastTheme { get; internal set; } = ReadContrastTheme;

    /// How much bigger text should be, from 1 to 2.25. It comes on top of the display scaling.
    public static Func<float> TextSize { get; internal set; } = () =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Accessibility", "TextScaleFactor", 100) is int percent
            ? Math.Clamp(percent, 100, 225) / 100f : 1;

    // Not SystemInformation.HighContrast: it remembers its answer, and can still give the old one just after a change.
    private static unsafe bool ReadContrastTheme()
    {
        var theme = new HIGHCONTRASTW { cbSize = (uint)sizeof(HIGHCONTRASTW) };
        return PInvoke.SystemParametersInfo(SYSTEM_PARAMETERS_INFO_ACTION.SPI_GETHIGHCONTRAST, theme.cbSize, &theme, 0)
            && theme.dwFlags.HasFlag(HIGHCONTRASTW_FLAGS.HCF_HIGHCONTRASTON);
    }
}
