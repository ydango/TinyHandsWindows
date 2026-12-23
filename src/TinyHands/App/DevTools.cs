#if DEVTOOLS
using System.Drawing.Imaging;
using System.Globalization;

namespace TinyHands;

/// Self-checks for developers, in Debug builds (or with -p:DevTools=true) only. They write files
/// to paths given on the command line, which a shipped exe should never do. See docs/CONTRIBUTING.md.
internal static class DevTools
{
    /// Runs a developer check if the arguments ask for one.
    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        var mode = args.FirstOrDefault();
        if (mode is not ("--render-test" or "--toolbar-test" or "--settings-test" or "--multimon-test" or "--toolbar-monitors" or "--bench" or "--package-logos" or "--app-icon"))
        {
            return false;
        }
        ApplicationConfiguration.Initialize();
        Settings.Load();
        switch (mode)
        {
            case "--render-test" when args.Length >= 3:
                // --render-test <style id> <out.png> [width height]
                var style = PointerStyles.Find(args[1]) ?? PointerStyles.All[0];
                int w = args.Length >= 5 ? int.Parse(args[3], CultureInfo.InvariantCulture) : 1920, h = args.Length >= 5 ? int.Parse(args[4], CultureInfo.InvariantCulture) : 1080;
                Overlay.RenderTest(args[2], style, w, h);
                break;
            case "--toolbar-test" when args.Length >= 2:
                ToolbarTest(args[1]);
                break;
            case "--settings-test" when args.Length >= 2:
                SettingsTest(args[1]);
                break;
            case "--multimon-test" when args.Length >= 2:
                File.WriteAllLines(args[1], Overlay.MultiMonitorTest());
                break;
            case "--toolbar-monitors" when args.Length >= 2:
                ToolbarOnEachMonitor(args[1]);
                break;
            case "--package-logos" when args.Length >= 2:
                PackageLogos(args[1]);
                break;
            case "--app-icon" when args.Length >= 2:
                AppIcon(args[1]);
                break;
            case "--bench":
                Bench(args.Length > 1 ? args[1] : "bench.txt");
                break;
            default:
                Console.Error.WriteLine($"{mode}: missing arguments (see docs/CONTRIBUTING.md)");
                exitCode = 2;
                break;
        }
        return true;
    }

    /// Commands that freeze a thread, so you can watch the watchdog give the mouse back.
    public static void RunDebugCommand(CommandVerb verb, Overlay overlay)
    {
        switch (verb)
        {
            case CommandVerb.DebugHangRender:
                overlay.Post(() => Thread.Sleep(4000));
                break;
            case CommandVerb.DebugHangUi:
                Thread.Sleep(4500);
                break;
        }
    }

    private static Toolbar NewToolbar()
    {
        var bar = new Toolbar();
        _ = bar.Handle;
        Thumbnails.RequestAll();
        bar.SetSelected(Settings.Current.ChosenPointer());
        return bar;
    }

    private static void PumpFor(int ms)
    {
        var until = DateTime.Now.AddMilliseconds(ms);
        while (DateTime.Now < until) { Application.DoEvents(); Thread.Sleep(15); }
    }

    private static void Save(Control control, string path)
    {
        using var bmp = new Bitmap(control.Width, control.Height);
        control.DrawToBitmap(bmp, new Rectangle(0, 0, control.Width, control.Height));
        bmp.Save(path);
    }

    private static void ToolbarTest(string path)
    {
        using var bar = NewToolbar();
        bar.PlaceOn(new Rectangle(0, 0, 1600, 900));
        bar.ShowHint("Click to tap · Drag to draw · Esc to exit", 10000);
        PumpFor(2000);
        Save(bar, path);
    }

    private static void SettingsTest(string path)
    {
        using var window = new SettingsWindow(_ => { });
        window.Show();
        PumpFor(500);
        Save(window, path);
    }

    /// Shows the toolbar briefly on each monitor and records its size and DPI there.
    private static void ToolbarOnEachMonitor(string folder)
    {
        using var bar = NewToolbar();
        var lines = new List<string>();
        int n = 0;
        foreach (var screen in Screen.AllScreens)
        {
            bar.PlaceOn(screen.WorkingArea);
            bar.Show();
            PumpFor(900);
            var b = bar.Bounds;
            var wa = screen.WorkingArea;
            bool centred = Math.Abs((b.Left + b.Width / 2) - (wa.Left + wa.Width / 2)) <= 2 && b.Bottom <= wa.Bottom && b.Top >= wa.Top;
            lines.Add($"{screen.DeviceName} work={wa} dpi={bar.DeviceDpi} toolbar={b} {(centred ? "centred at bottom" : "MISPLACED")}");
            Save(bar, Path.Combine(folder, $"toolbar_{n++}.png"));
        }
        bar.Hide();
        File.WriteAllLines(Path.Combine(folder, "toolbar_monitors.txt"), lines);
    }

    /// Draws the package's logos (packaging/msix/Images) from the tray icon's purple badge. The endings are
    /// Windows' own names for the sizes: scale is the display scaling, targetsize an exact icon size.
    private static void PackageLogos(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (int scale in new[] { 100, 200 })
        {
            Logo($"StoreLogo.scale-{scale}", 50 * scale / 100, 50 * scale / 100);
            Logo($"Square44x44Logo.scale-{scale}", 44 * scale / 100, 36 * scale / 100);
            Logo($"Square150x150Logo.scale-{scale}", 150 * scale / 100, 96 * scale / 100);
        }
        foreach (int size in new[] { 16, 24, 32, 48, 256 })
        {
            Logo($"Square44x44Logo.targetsize-{size}_altform-unplated", size, size);
        }

        void Logo(string name, int size, int badgeSize)
        {
            using var logo = new Bitmap(size, size);
            using var g = Graphics.FromImage(logo);
            using var badge = TrayIcon.Draw(on: true, lightTaskbar: false, badgeSize);
            g.DrawImage(badge, new Rectangle((size - badgeSize) / 2, (size - badgeSize) / 2, badgeSize, badgeSize));
            logo.Save(Path.Combine(folder, name + ".png"));
        }
    }

    /// Draws the exe's icon (TinyHands.ico) from the same badge. An .ico file is a header, one 16-byte
    /// entry for each size, and then the pictures, which may be PNGs.
    private static void AppIcon(string path)
    {
        int[] sizes = [16, 20, 24, 32, 40, 48, 64, 256];
        var pictures = sizes.Select(size =>
        {
            using var badge = TrayIcon.Draw(on: true, lightTaskbar: false, size);
            using var png = new MemoryStream();
            badge.Save(png, ImageFormat.Png);
            return png.ToArray();
        }).ToList();

        using var file = new BinaryWriter(File.Create(path));
        file.Write((short)0);
        file.Write((short)1); // an icon, not a cursor
        file.Write((short)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            file.Write((byte)sizes[i]); // width and height; 256 is written as 0
            file.Write((byte)sizes[i]);
            file.Write((short)0); // no palette
            file.Write((short)1); // colour planes
            file.Write((short)32); // bits per pixel
            file.Write(pictures[i].Length);
            file.Write(offset);
            offset += pictures[i].Length;
        }
        pictures.ForEach(file.Write);
    }

    private static void Bench(string path)
    {
        var lines = new List<string>();
        foreach (var id in new[] { "classic", "lavender", "robot", "laser" })
        {
            if (PointerStyles.Find(id) is { } s)
            {
                lines.Add(Overlay.Bench(s, 1920, 1080, 240));
                lines.Add(Overlay.Bench(s, 3840, 2160, 240));
            }
        }
        File.WriteAllLines(path, lines);
    }
}
#endif
