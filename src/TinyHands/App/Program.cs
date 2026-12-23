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
        // Whatever happens, never leave the user with an invisible cursor.
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Crash(e.ExceptionObject as Exception);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => CursorHider.Restore();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        Run(instance, command);
        return 0;
    }

    /// Starts TinyHands and returns when it quits. The tests call it with a claim of their own, and use `started`
    /// to get hold of the app.
    internal static void Run(SingleInstance instance, string? command, Action<TrayApp>? started = null)
    {
        Settings.Load();
        CursorHider.Restore(); // repair blank cursors if a previous run crashed
        if (!AppPackage.IsPackaged) UrlScheme.Register(); // a package's links are in its manifest

        var app = new TrayApp();
        // An error on this thread doesn't end TinyHands, so the pointer has to be turned off as well.
        Application.ThreadException += (_, e) =>
        {
            Crash(e.Exception);
            app.TurnOffAfterError();
        };
        instance.Listen(line => app.Invoker.BeginInvoke(() => app.Handle(line)));
        if (command != null)
        {
            app.Invoker.BeginInvoke(() => app.Handle(command));
        }
        Log.Write($"started {Application.ProductVersion}");
        started?.Invoke(app);
        Application.Run(app);
    }

    internal static void Crash(Exception? e)
    {
        CursorHider.Restore();
        Log.Write($"crash: {e}");
    }
}
