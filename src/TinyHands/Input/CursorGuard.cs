using System.Diagnostics;
using System.Globalization;

namespace TinyHands;

/// Starts TinyHandsHelper.exe, which gives the user's cursor back if TinyHands is killed while it is hidden.
///
/// It starts just before the cursor is hidden for the first time, waits, and ends right after TinyHands does.
internal static class CursorGuard
{
    private const string FileName = "TinyHandsHelper.exe";
    private static Process? _helper;

    /// The program to start as the helper, or null for none: only the real TinyHands.exe starts it, not the tests.
    internal static string? Exe { get; set; } =
        Path.GetFileName(Environment.ProcessPath) is "TinyHands.exe" ? Path.Combine(AppContext.BaseDirectory, FileName) : null;

    /// Starts the helper, unless it is running already.
    public static void Start()
    {
        if (Exe == null || _helper is { HasExited: false }) return;
        try
        {
            _helper?.Dispose();
            _helper = Process.Start(new ProcessStartInfo(Exe, [Environment.ProcessId.ToString(CultureInfo.InvariantCulture)]) { UseShellExecute = false });
        }
        catch (Exception e)
        {
            Log.Write($"no helper to restore the cursor: {e.Message}"); // the pointer works without it
        }
    }
}
