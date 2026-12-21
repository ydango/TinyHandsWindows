namespace TinyHand;

/// Decides when TinyHand has stopped responding badly enough to give the mouse back.
internal static class Watchdog
{
    public const long RenderStallMs = 2000;
    public const long UiStallMs = 3000;

    /// <returns>Why to trip, or null to leave things alone.</returns>
    public static string? Check(bool active, long renderAgeMs, long uiAgeMs)
    {
        if (!active) return null;
        if (renderAgeMs > RenderStallMs) return $"render thread stalled for {renderAgeMs} ms";
        if (uiAgeMs > UiStallMs) return $"UI thread stalled for {uiAgeMs} ms";
        return null;
    }
}
