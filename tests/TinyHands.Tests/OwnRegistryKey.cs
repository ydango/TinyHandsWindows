using Microsoft.Win32;

namespace TinyHands.Tests;

/// Gives "Start with Windows" and tinyhands:// links a registry key of the tests' own, and removes it afterwards.
internal sealed class OwnRegistryKey : IDisposable
{
    public string Path { get; } = $@"Software\TinyHands.Tests.{Guid.NewGuid():N}";
    public string RealRunKey { get; } = StartWithWindows.RunKey;
    public string RealLinkKey { get; } = UrlScheme.Key;

    public OwnRegistryKey()
    {
        StartWithWindows.RunKey = Path;
        UrlScheme.Key = $@"{Path}\tinyhands";
    }

    public void Dispose()
    {
        StartWithWindows.RunKey = RealRunKey;
        UrlScheme.Key = RealLinkKey;
        Registry.CurrentUser.DeleteSubKeyTree(Path, throwOnMissingSubKey: false);
    }
}
