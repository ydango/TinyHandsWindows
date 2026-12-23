using Microsoft.Win32;

namespace TinyHands;

/// The "Start with Windows" option. Windows keeps it in the registry, so it isn't in settings.json.
/// An installed package uses Windows Settings instead: see <see cref="AppPackage.OpenStartupSettings"/>.
internal static class StartWithWindows
{
    /// Only the tests change it, to stay away from what really starts with Windows.
    internal static string RunKey { get; set; } = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool IsOn
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("TinyHands") is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value)
            {
                key.SetValue("TinyHands", $"\"{Environment.ProcessPath}\"");
            }
            else
            {
                key.DeleteValue("TinyHands", false);
            }
        }
    }
}
