using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace TinyHandsHelper;

/// Gives the user's cursor back if TinyHands is killed while it is hidden, for example in Task Manager. A killed program
/// gets no chance to do that itself. TinyHands starts this program (see CursorGuard) and passes its own process ID.
///
/// It can't tell a kill from a normal end, and doesn't need to: restoring the cursor once more does no harm.
internal static partial class Program
{
    private const uint SPI_SETCURSORS = 0x57;

    private static int Main(string[] args) => Run(args, () => SystemParametersInfo(SPI_SETCURSORS, 0, 0, 0));

    /// Waits for the process whose ID is in `args` to end, and then calls `restoreCursor`. Returns the exit code.
    internal static int Run(string[] args, Action restoreCursor)
    {
        if (args is not [var id] || !int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out int processId))
        {
            return 1; // not started by TinyHands
        }
        try
        {
            using var app = Process.GetProcessById(processId);
            app.WaitForExit();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            // it has ended already
        }
        restoreCursor();
        return 0;
    }

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint action, uint param, nint value, uint flags);
}
