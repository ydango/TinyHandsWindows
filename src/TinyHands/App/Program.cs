namespace TinyHands;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var command = args.FirstOrDefault();
#if DEVTOOLS
        if (DevTools.TryRun(args, out int exitCode))
        {
            return exitCode;
        }
#endif
        using var instance = SingleInstance.TryClaim();
        if (instance == null)
        {
            // Another copy of TinyHands is running: hand it the command (or just say hello) and leave.
            return SingleInstance.Send(command ?? "hello") ? 0 : 1;
        }

        ApplicationConfiguration.Initialize();
        Settings.Load();
        CursorHider.Restore(); // repair blank cursors if a previous run crashed
        if (!AppPackage.IsPackaged) UrlScheme.Register(); // a package's links are in its manifest

        // Whatever happens, never leave the user with an invisible cursor.
        Application.ThreadException += (_, e) => Crash(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Crash(e.ExceptionObject as Exception);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => CursorHider.Restore();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        var app = new TrayApp();
        instance.Listen(line => app.Invoker.BeginInvoke(() => app.Handle(line)));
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
}
