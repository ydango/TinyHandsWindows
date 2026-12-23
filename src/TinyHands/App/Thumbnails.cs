namespace TinyHands;

/// Builds pointer thumbnails off the UI thread (decoding the big hand pictures takes a moment).
internal static class Thumbnails
{
    public static event Action<string, Bitmap>? Ready;
    private static readonly HashSet<string> Requested = new();
    private static int _generation; // goes up when the pictures are reloaded

    /// Starts building a thumbnail, once per pointer until <see cref="Forget"/>. The laser dot has none: it is drawn directly.
    public static void Request(string id)
    {
        if (PointerStyles.Find(id) is not { IsLaser: false } style)
        {
            return;
        }
        int generation;
        lock (Requested)
        {
            if (!Requested.Add(id)) return;
            generation = _generation;
        }
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                using var asset = HandAsset.Load(style);
                if (asset == null) return;
                var thumbnail = asset.Thumbnail(64);
                lock (Requested)
                {
                    if (generation == _generation) Ready?.Invoke(id, thumbnail); // or it may show the old picture
                }
            }
            catch (Exception e)
            {
                Log.Write($"no thumbnail for {id}: {e.Message}"); // out of memory, for example; it must not end the app
            }
        });
    }

    /// Every thumbnail can be requested again, and any still being built are dropped.
    public static void Forget()
    {
        lock (Requested)
        {
            _generation++;
            Requested.Clear();
        }
    }

    public static void RequestAll()
    {
        foreach (var s in PointerStyles.All) Request(s.Id);
    }
}
