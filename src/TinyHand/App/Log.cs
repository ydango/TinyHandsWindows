namespace TinyHand;

/// %APPDATA%\TinyHand\tinyhand.log: what TinyHand did, for troubleshooting. Never records keys or screen content.
internal static class Log
{
    private static readonly object Gate = new();
    private static string FilePath => Path.Combine(Settings.Directory, "tinyhand.log");

    /// Tests turn this off so they never write to the user's log.
    internal static bool Enabled = true;

    public static void Write(string line)
    {
        if (!Enabled) return;
        try
        {
            lock (Gate)
            {
                System.IO.Directory.CreateDirectory(Settings.Directory);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > 512 * 1024)
                {
                    File.Move(FilePath, FilePath + ".old", true);
                }
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {line}{Environment.NewLine}");
            }
        }
        catch
        {
            // logging must never take the app down
        }
    }
}
