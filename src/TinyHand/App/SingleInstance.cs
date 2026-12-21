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
    private readonly Mutex _mutex;

    private SingleInstance(Mutex mutex) => _mutex = mutex;

    private static string PipeName => $"TinyHand-{Process.GetCurrentProcess().SessionId}-{Environment.UserName}";

    /// Returns the claim if this is the first TinyHand in the session, or null if one is already running.
    public static SingleInstance? TryClaim()
    {
        var mutex = new Mutex(true, @"Local\TinyHand.SingleInstance", out bool first);
        if (first)
        {
            return new SingleInstance(mutex);
        }
        mutex.Dispose();
        return null;
    }

    /// Hands a command to the running TinyHand. Retries for a couple of seconds, since it may still be starting.
    public static bool Send(string command)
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
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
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
