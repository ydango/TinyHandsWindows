using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;

namespace TinyHands.Tests;

/// Uses real mutexes and pipes, under a new name for each test, so a copy of TinyHands that is running never notices.
public class SingleInstanceTests
{
    private string _name = null!, _oldName = null!;
    private SingleInstance? _first;
    private BlockingCollection<string> _received = null!;

    [SetUp]
    public void Claim()
    {
        _name = $"TinyHandsTest-{Guid.NewGuid():N}";
        _oldName = $"{_name}-old";
        _received = new BlockingCollection<string>();
        _first = SingleInstance.TryClaim(_name, _oldName);
    }

    [TearDown]
    public void Release()
    {
        _first?.Dispose();
        _received.Dispose();
    }

    private bool Send(string command) => SingleInstance.Send(command, _name, _oldName);

    private string? NextCommand() => _received.TryTake(out var line, TimeSpan.FromSeconds(5)) ? line : null;

    [Test]
    public void Only_the_first_one_gets_the_claim()
    {
        Assert.That(_first, Is.Not.Null);
        Assert.That(SingleInstance.TryClaim(_name, _oldName), Is.Null);
    }

    [Test]
    public void After_the_first_one_quits_another_can_start()
    {
        _first!.Dispose();
        _first = SingleInstance.TryClaim(_name, _oldName);
        Assert.That(_first, Is.Not.Null);
    }

    /// Version 1.0.0 only knows the old name.
    [Test]
    public void The_old_version_cannot_start_while_this_one_runs()
    {
        using var old = new Mutex(true, $@"Local\{_oldName}.SingleInstance", out bool first);
        Assert.That(first, Is.False);
    }

    [Test]
    public void This_version_cannot_start_while_the_old_one_runs()
    {
        _first!.Dispose();
        using (new Mutex(true, $@"Local\{_oldName}.SingleInstance", out bool first))
        {
            Assert.That(first, Is.True);
            Assert.That(SingleInstance.TryClaim(_name, _oldName), Is.Null);
        }
        _first = SingleInstance.TryClaim(_name, _oldName); // giving up must leave neither name taken
        Assert.That(_first, Is.Not.Null);
    }

    [Test]
    public void Old_and_new_versions_pass_commands_to_each_other()
    {
        _first!.Listen(_received.Add);
        Assert.That(SingleInstance.Send("hello", _oldName, "nobody", attempts: 1), Is.True, "old to new");
        Assert.That(NextCommand(), Is.EqualTo("hello"));
        Assert.That(SingleInstance.Send("quit", "nobody", _oldName, attempts: 1), Is.True, "new to old");
        Assert.That(NextCommand(), Is.EqualTo("quit"));
    }

    [Test]
    public void A_later_launch_passes_its_command_on()
    {
        _first!.Listen(_received.Add);
        Assert.That(Send("tinyhands://style/robot"), Is.True);
        Assert.That(NextCommand(), Is.EqualTo("tinyhands://style/robot"));
    }

    [Test]
    public void Commands_sent_one_after_another_all_arrive_in_order()
    {
        _first!.Listen(_received.Add);
        var sent = Enumerable.Range(0, 50).Select(i => $"style/{i}").ToArray();
        foreach (var command in sent) Assert.That(Send(command), Is.True);
        Assert.That(sent.Select(_ => NextCommand()).ToArray(), Is.EqualTo(sent));
    }

    [Test]
    public void A_command_sent_while_tinyhands_is_still_starting_waits_for_it()
    {
        var sending = Task.Run(() => Send("on"));
        Thread.Sleep(300);
        _first!.Listen(_received.Add);
        Assert.That(NextCommand(), Is.EqualTo("on"));
        Assert.That(sending.Result, Is.True);
    }

    [Test]
    public void Sending_fails_when_nothing_is_listening() =>
        Assert.That(SingleInstance.Send("on", _name, _oldName, attempts: 1), Is.False);

    [Test]
    public void Empty_and_overlong_lines_are_dropped()
    {
        _first!.Listen(_received.Add);
        var longest = new string('x', Command.MaxLength);
        foreach (var line in new[] { "", "   ", longest + "x", longest, "off" }) Send(line);
        Assert.That(NextCommand(), Is.EqualTo(longest));
        Assert.That(NextCommand(), Is.EqualTo("off"));
    }

    [Test]
    public void An_endless_line_is_given_up_at_the_limit()
    {
        var endless = new StringReader(new string('x', 100_000));
        Assert.That(SingleInstance.ReadShortLine(endless), Is.Null);
        Assert.That(endless.ReadToEnd(), Has.Length.EqualTo(100_000 - Command.MaxLength - 1), "the rest was never read");
    }

    [Test]
    public void Only_the_first_line_of_a_connection_counts()
    {
        _first!.Listen(_received.Add);
        Send("on\nquit");
        Send("off");
        Assert.That(NextCommand(), Is.EqualTo("on"));
        Assert.That(NextCommand(), Is.EqualTo("off"));
    }

    [Test]
    public void A_command_that_fails_does_not_stop_the_listening()
    {
        _first!.Listen(line =>
        {
            if (line == "bad") throw new InvalidOperationException("planted");
            _received.Add(line);
        });
        Send("bad");
        Send("on");
        Assert.That(NextCommand(), Is.EqualTo("on"));
    }

    [Test]
    public void The_pipe_is_open_to_this_windows_account_only()
    {
        _first!.Listen(_received.Add);
        using var client = new NamedPipeClientStream(".", SingleInstance.PipeName(_name), PipeDirection.Out);
        client.Connect(5000);
        var allowed = client.GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<PipeAccessRule>().Where(r => r.AccessControlType == AccessControlType.Allow).Select(r => r.IdentityReference);
        using var me = WindowsIdentity.GetCurrent();
        // Owner is this account, or the Administrators group when running as administrator (as CI does).
        Assert.That(allowed, Is.EqualTo(new[] { me.Owner }));
    }
}
