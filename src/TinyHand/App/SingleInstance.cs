using System.Diagnostics;
using System.IO.Pipes;

namespace TinyHand;

/// Makes sure only one TinyHand runs per user session, and lets later launches (a second
/// TinyHand.exe, a tinyhand:// link) pass their command to the one that is running.
///
/// The command pipe only accepts connections from the same Windows account, and only reads one
/// short line per connection. The line is then parsed by <see cref="Command.Parse"/>, which
/// recognises a fixed list of commands and ignores everything else.
internal sealed class SingleInstance : IDisposable
{
    private const int MaxLine = Command.MaxLength;
    private const string AppName = "TinyHand"; // the tests use other names, to stay away from a TinyHand that is running
    private readonly Mutex _mutex;
    private readonly string _name;

    private SingleInstance(Mutex mutex, string name)
    {
        _mutex = mutex;
        _name = name;
    }

    internal static string PipeName(string name) => $"{name}-{Process.GetCurrentProcess().SessionId}-{Environment.UserName}";

    /// Returns the claim if this is the first TinyHand in the session, or null if one is already running.
    public static SingleInstance? TryClaim(string name = AppName)
    {
        var mutex = new Mutex(true, $@"Local\{name}.SingleInstance", out bool first);
        if (first)
        {
            return new SingleInstance(mutex, name);
        }
        mutex.Dispose();
        return null;
    }

    /// Hands a command to the running TinyHand. Retries for a few seconds, since it may still be starting.
    /// Returns false if nothing took it.
    public static bool Send(string command, string name = AppName, int attempts = 10)
    {
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", PipeName(name), PipeDirection.Out, PipeOptions.CurrentUserOnly);
                client.Connect(500);
                using var writer = new StreamWriter(client);
                writer.WriteLine(command);
                writer.Flush();
                return true;
            }
            catch (Exception)
            {
                Thread.Sleep(200);
            }
        }
        return false;
    }

    /// Starts listening for commands from later launches; `onCommand` is called on a background thread.
    public void Listen(Action<string> onCommand)
    {
        var thread = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName(_name), PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                    server.WaitForConnection();
                    using var reader = new StreamReader(server);
                    var line = reader.ReadLine();
                    if (!string.IsNullOrWhiteSpace(line) && line.Length <= MaxLine)
                    {
                        onCommand(line);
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

    public void Dispose() => _mutex.Dispose();
}
