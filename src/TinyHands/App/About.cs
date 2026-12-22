using System.Diagnostics;
using System.Reflection;

namespace TinyHands;

/// This version of TinyHands, and its pages on GitHub.
internal static class About
{
    public const string HomePage = "https://github.com/ydango/TinyHandsWindows";
    public const string ReleasesPage = HomePage + "/releases";

    /// Such as "1.2.3". The build adds "+" and the commit, which is only of use in the log.
    public static string Version { get; } =
        typeof(About).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    /// Opens a page in the user's browser. Only the tests change it, so that they open nothing.
    internal static Action<string> Open { get; set; } = url =>
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e)
        {
            Log.Write($"could not open {url}: {e.Message}"); // no browser, for example
        }
    };
}
