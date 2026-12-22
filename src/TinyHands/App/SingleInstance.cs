using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;

namespace TinyHands;

/// Makes sure only one copy of TinyHands runs per user session, and lets later launches (a second
/// TinyHands.exe, a tinyhands:// link) pass their command to the one that is running.
///
/// The command pipe only accepts connections from the same Windows account, and only reads one
/// short line per connection. The line is then parsed by <see cref="Command.Parse"/>, which
/// recognises a fixed list of commands and ignores everything else.
///
/// It doesn't matter how a copy was installed: the zip and the Windows package share the same mutex and
/// pipe. Version 1.0.0 was called TinyHand and looks for that name, so both names are claimed and answered.
/// The setup program (packaging/setup/TinyHands.iss) uses the same names to close a running copy.
internal sealed class SingleInstance : IDisposable
{
    private const int MaxLine = Command.MaxLength;
    private const string AppName = "TinyHands", OldAppName = "TinyHand";
    private readonly Mutex _mutex, _oldMutex;
    private readonly string _name, _oldName;

    private SingleInstance(Mutex mutex, string name, Mutex oldMutex, string oldName)
    {
        (_mutex, _name) = (mutex, name);
        (_oldMutex, _oldName) = (oldMutex, oldName);
    }

    internal static string PipeName(string name) => $"{name}-{Process.GetCurrentProcess().SessionId}-{Environment.UserName}";

    /// Returns the claim if this is the first copy in the session, or null if one is already running.
    public static SingleInstance? TryClaim() => TryClaim(AppName, OldAppName);

    /// The tests use names of their own, to stay away from a copy that is running.
    internal static SingleInstance? TryClaim(string name, string oldName)
    {
        if (ClaimMutex(name) is not { } mutex)
        {
            return null;
        }
        if (ClaimMutex(oldName) is not { } oldMutex)
        {
            mutex.Dispose();
            return null;
        }
        return new SingleInstance(mutex, name, oldMutex, oldName);
    }

    private static Mutex? ClaimMutex(string name)
    {
        var mutex = new Mutex(true, $@"Local\{name}.SingleInstance", out bool first);
        if (first)
        {
            return mutex;
        }
        mutex.Dispose();
        return null;
    }

    /// Hands a command to the copy that is running. Retries for a few seconds, since it may still be starting.
    /// Returns false if nothing took it.
    public static bool Send(string command) => Send(command, AppName, OldAppName);

    internal static bool Send(string command, string name, string oldName, int attempts = 10)
    {
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            if (TrySend(command, name) || TrySend(command, oldName))
            {
                return true;
            }
            Thread.Sleep(200);
        }
        return false;
    }

    private static bool TrySend(string command, string name)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName(name), PipeDirection.Out,
                PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification); // whoever listens can't act as this user
            client.Connect(250);
            using var writer = new StreamWriter(client);
            writer.WriteLine(command);
            writer.Flush();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// Starts listening for commands from later launches; `onCommand` is called on background threads.
    public void Listen(Action<string> onCommand)
    {
        Listen(_name, onCommand);
        Listen(_oldName, onCommand);
    }

    private static void Listen(string name, Action<string> onCommand)
    {
        var thread = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName(name), PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                    server.WaitForConnection();
                    using var reader = new StreamReader(server);
                    var line = ReadShortLine(reader);
                    if (!string.IsNullOrWhiteSpace(line))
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
        { IsBackground = true, Name = "TinyHands commands" };
        thread.Start();
    }

    /// Reads up to the end of the line, or returns null as soon as the line is too long, so an endless one can't fill the memory.
    internal static string? ReadShortLine(TextReader reader)
    {
        var line = new StringBuilder();
        while (reader.Read() is var c && c is not (-1 or '\r' or '\n'))
        {
            if (line.Length == MaxLine) return null;
            line.Append((char)c);
        }
        return line.ToString();
    }

    public void Dispose()
    {
        _mutex.Dispose();
        _oldMutex.Dispose();
    }
}
