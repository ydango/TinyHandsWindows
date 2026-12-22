using Microsoft.Win32;

namespace TinyHands.Tests;

/// Gives "Start with Windows" a registry key of the tests' own, and removes it afterwards.
internal sealed class OwnRunKey : IDisposable
{
    public string Path { get; } = $@"Software\TinyHands.Tests.{Guid.NewGuid():N}";
    public string RealRunKey { get; } = Settings.RunKey;

    public OwnRunKey() => Settings.RunKey = Path;

    public void Dispose()
    {
        Settings.RunKey = RealRunKey;
        Registry.CurrentUser.DeleteSubKeyTree(Path, throwOnMissingSubKey: false);
    }
}
