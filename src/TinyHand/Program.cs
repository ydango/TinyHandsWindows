using System.Diagnostics;
using System.IO.Pipes;
using Microsoft.Win32;

namespace TinyHand;

internal static class Program
{
    private static string PipeName => $"TinyHand-{Process.GetCurrentProcess().SessionId}-{Environment.UserName}";

    [STAThread]
    private static int Main(string[] args)
    {
        var command = args.FirstOrDefault();
#if DEVTOOLS
        if (command == "--render-test" && args.Length >= 3)
        {
            // TinyHand.exe --render-test <style id> <out.png> [width height]
            ApplicationConfiguration.Initialize();
            Settings.Load();
            var style = PointerStyles.Find(args[1]) ?? PointerStyles.All[0];
            int w = args.Length >= 5 ? int.Parse(args[3]) : 1920, h = args.Length >= 5 ? int.Parse(args[4]) : 1080;
            Overlay.RenderTest(args[2], style, w, h);
            return 0;
        }
        if (command == "--toolbar-test" && args.Length >= 2)
        {
            ApplicationConfiguration.Initialize();
            Settings.Load();
            using var bar = new Toolbar();
            _ = bar.Handle;
            Thumbnails.RequestAll();
            bar.SetSelected(PointerStyles.Saved);
            bar.PlaceOn(new Rectangle(0, 0, 1600, 900));
            bar.ShowHint("Click to tap · Drag to draw · Esc to exit", 10000);
            var until = DateTime.Now.AddSeconds(2);
            while (DateTime.Now < until) { Application.DoEvents(); Thread.Sleep(20); }
            using var bmp = new Bitmap(bar.Width, bar.Height);
            bar.DrawToBitmap(bmp, new Rectangle(0, 0, bar.Width, bar.Height));
            bmp.Save(args[1]);
            return 0;
        }
        if (command == "--multimon-test" && args.Length >= 2)
        {
            ApplicationConfiguration.Initialize();
            Settings.Load();
            File.WriteAllLines(args[1], Overlay.MultiMonitorTest());
            return 0;
        }
        if (command == "--toolbar-monitors" && args.Length >= 2)
        {
            // Shows the toolbar briefly on each monitor and records its size and DPI there.
            ApplicationConfiguration.Initialize();
            Settings.Load();
            using var bar = new Toolbar();
            _ = bar.Handle;
            Thumbnails.RequestAll();
            bar.SetSelected(PointerStyles.Saved);
            var lines = new List<string>();
            int n = 0;
            foreach (var screen in Screen.AllScreens)
            {
                bar.PlaceOn(screen.WorkingArea);
                bar.Show();
                var until = DateTime.Now.AddMilliseconds(900);
                while (DateTime.Now < until) { Application.DoEvents(); Thread.Sleep(15); }
                var b = bar.Bounds;
                var wa = screen.WorkingArea;
                bool centred = Math.Abs((b.Left + b.Width / 2) - (wa.Left + wa.Width / 2)) <= 2 && b.Bottom <= wa.Bottom && b.Top >= wa.Top;
                lines.Add($"{screen.DeviceName} work={wa} dpi={bar.DeviceDpi} toolbar={b} {(centred ? "centred at bottom" : "MISPLACED")}");
                using var bmp = new Bitmap(bar.Width, bar.Height);
                bar.DrawToBitmap(bmp, new Rectangle(0, 0, bar.Width, bar.Height));
                bmp.Save(Path.Combine(args[1], $"toolbar_{n++}.png"));
            }
            bar.Hide();
            File.WriteAllLines(Path.Combine(args[1], "toolbar_monitors.txt"), lines);
            return 0;
        }
        if (command == "--bench")
        {
            ApplicationConfiguration.Initialize();
            Settings.Load();
            var lines = new List<string>();
            foreach (var id in new[] { "classic", "lavender", "robot", "laser" })
            {
                if (PointerStyles.Find(id) is { } s)
                {
                    lines.Add(Overlay.Bench(s, 1920, 1080, 240));
                    lines.Add(Overlay.Bench(s, 3840, 2160, 240));
                }
            }
            File.WriteAllLines(args.Length > 1 ? args[1] : "bench.txt", lines);
            return 0;
        }
#endif
        using var mutex = new Mutex(true, @"Local\TinyHand.SingleInstance", out bool first);
        if (!first)
        {
            // Another TinyHand is running: hand it the command (or just say hello) and leave.
            return Send(command ?? "hello") ? 0 : 1;
        }

        ApplicationConfiguration.Initialize();
        Settings.Load();
        CursorHider.Restore(); // repair blank cursors if a previous run crashed
        RegisterUrlScheme();

        Application.ThreadException += (_, e) => Crash(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Crash(e.ExceptionObject as Exception);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => CursorHider.Restore();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        var app = new TrayApp();
        StartPipeServer(app);
        if (command != null)
        {
            app.Invoker.BeginInvoke(() => app.Handle(command));
        }
        Log.Write($"started {Application.ProductVersion}");
        Application.Run(app);
        return 0;
    }

    private static void Crash(Exception? e)
    {
        CursorHider.Restore();
        Log.Write($"crash: {e}");
    }

    private static bool Send(string command)
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                client.Connect(500);
                using var writer = new StreamWriter(client);
                writer.WriteLine(command);
                writer.Flush();
                return true;
            }
            catch (Exception)
            {
                Thread.Sleep(200); // the first instance may still be starting
            }
        }
        return false;
    }

    private static void StartPipeServer(TrayApp app)
    {
        var thread = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                    server.WaitForConnection();
                    using var reader = new StreamReader(server);
                    var line = reader.ReadLine();
                    if (!string.IsNullOrWhiteSpace(line) && line.Length < 512)
                    {
                        app.Invoker.BeginInvoke(() => app.Handle(line));
                    }
                }
                catch (Exception e)
                {
                    Log.Write($"command pipe: {e.Message}");
                    Thread.Sleep(500);
                }
            }
        })
        { IsBackground = true, Name = "TinyHand commands" };
        thread.Start();
    }

    /// Registers tinyhand:// for the current user, pointing at this exe.
    private static void RegisterUrlScheme()
    {
        try
        {
            var exe = Environment.ProcessPath!;
            var command = $"\"{exe}\" \"%1\"";
            using var root = Registry.CurrentUser.CreateSubKey(@"Software\Classes\tinyhand");
            using var cmdKey = root.CreateSubKey(@"shell\open\command");
            if (cmdKey.GetValue(null) as string == command)
            {
                return;
            }
            root.SetValue(null, "URL:TinyHand");
            root.SetValue("URL Protocol", "");
            using (var icon = root.CreateSubKey("DefaultIcon")) icon.SetValue(null, $"\"{exe}\",0");
            cmdKey.SetValue(null, command);
        }
        catch (Exception e)
        {
            Log.Write($"could not register tinyhand:// links: {e.Message}");
        }
    }
}
