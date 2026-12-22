using System.Diagnostics;
using Windows.Win32;

namespace TinyHands;

/// Whether this copy of TinyHands was installed as a Windows package (an MSIX, as the Microsoft Store uses)
/// instead of being unzipped. Windows itself sets up a package's tinyhands:// links and starting with
/// Windows, from packaging/msix/AppxManifest.xml, and gives it a data folder of its own.
internal static class AppPackage
{
    /// The package's identity, such as "TinyHands.Test_1a2b3c4d5e6f7", or null when not packaged.
    private static readonly string? FamilyName = ReadFamilyName();

    public static bool IsPackaged => FamilyName != null;

    /// Where TinyHands keeps its files. See <see cref="Settings.Directory"/>.
    public static string DataFolder => DataFolderFor(FamilyName,
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    /// Windows quietly sends what a package writes to %APPDATA% somewhere else, where File Explorer and
    /// scripts wouldn't find it. The package's LocalState folder is the same folder for everyone.
    internal static string DataFolderFor(string? familyName, string appData, string localAppData) =>
        familyName == null
            ? Path.Combine(appData, "TinyHands")
            : Path.Combine(localAppData, "Packages", familyName, "LocalState");

    /// Opens the page of Windows Settings with the switch for starting TinyHands with Windows.
    public static void OpenStartupSettings() =>
        Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true });

    private static unsafe string? ReadFamilyName()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10)) return null; // never happens, but the compiler can't know
        uint length = 256; // more than the longest family name
        char* name = stackalloc char[(int)length];
        var result = PInvoke.GetCurrentPackageFamilyName(&length, name);
        return result == 0 ? new string(name) : null; // fails when there is no package
    }
}
