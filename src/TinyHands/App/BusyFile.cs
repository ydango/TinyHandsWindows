namespace TinyHands;

/// Another program may be reading one of our files right now: a script, a virus scanner, a backup. That blocks
/// changing the file, but only for a moment.
internal static class BusyFile
{
    /// Changes a file, and tries again for a tenth of a second if that fails.
    public static void WhenFree(Action change)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                change();
                return;
            }
            // Windows says "in use" when writing to such a file, but "access denied" when replacing it.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 6)
            {
                Thread.Sleep(20);
            }
        }
    }
}
