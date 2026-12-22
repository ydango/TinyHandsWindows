namespace TinyHands;

/// Gives the mouse back if TinyHands stops responding while the pointer is on.
///
/// While the pointer is on, every click goes through TinyHands' hook. If its render thread or UI
/// thread hangs, clicks would stop working altogether. So a timer on a separate thread checks both
/// threads' heartbeats twice a second and, if either is stuck, calls <c>trip</c>, which removes the
/// hooks and restores the cursor without needing the stuck thread.
internal sealed class Watchdog : IDisposable
{
    public const long RenderStallMs = 2000;
    public const long UiStallMs = 3000;

    private readonly System.Windows.Forms.Timer _uiBeat = new() { Interval = 250 };
    private readonly System.Threading.Timer _check;
    private long _uiHeartbeat = Environment.TickCount64;

    /// Call on the UI thread, so the UI heartbeat ticks there.
    public Watchdog(Func<bool> active, Func<long> renderAgeMs, Action<string> trip)
    {
        _uiBeat.Tick += (_, _) => Volatile.Write(ref _uiHeartbeat, Environment.TickCount64);
        _uiBeat.Start();
        _check = new System.Threading.Timer(_ =>
        {
            long uiAge = Environment.TickCount64 - Volatile.Read(ref _uiHeartbeat);
            if (Check(active(), renderAgeMs(), uiAge) is { } reason)
            {
                trip(reason);
            }
        }, null, 500, 500);
    }

    /// Decides whether to trip. Returns why, or null to leave things alone.
    public static string? Check(bool active, long renderAgeMs, long uiAgeMs)
    {
        if (!active) return null;
        if (renderAgeMs > RenderStallMs) return $"render thread stalled for {renderAgeMs} ms";
        if (uiAgeMs > UiStallMs) return $"UI thread stalled for {uiAgeMs} ms";
        return null;
    }

    public void Dispose()
    {
        _check.Dispose();
        _uiBeat.Stop();
        _uiBeat.Dispose();
    }
}
