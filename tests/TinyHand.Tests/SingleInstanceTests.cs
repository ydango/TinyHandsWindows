using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;

namespace TinyHand.Tests;

/// Uses real mutexes and pipes, under a new name for each test, so a TinyHand that is running never notices.
public class SingleInstanceTests
{
    private string _name = null!;
    private SingleInstance? _first;
    private BlockingCollection<string> _received = null!;

    [SetUp]
    public void Claim()
    {
        _name = $"TinyHandTest-{Guid.NewGuid():N}";
        _received = new BlockingCollection<string>();
        _first = SingleInstance.TryClaim(_name);
    }

    [TearDown]
    public void Release()
    {
        _first?.Dispose();
        _received.Dispose();
    }

    private bool Send(string command) => SingleInstance.Send(command, _name);

    private string? NextCommand() => _received.TryTake(out var line, TimeSpan.FromSeconds(5)) ? line : null;

    [Test]
    public void Only_the_first_one_gets_the_claim()
    {
        Assert.That(_first, Is.Not.Null);
        Assert.That(SingleInstance.TryClaim(_name), Is.Null);
    }

    [Test]
    public void After_the_first_one_quits_another_can_start()
    {
        _first!.Dispose();
        _first = SingleInstance.TryClaim(_name);
        Assert.That(_first, Is.Not.Null);
    }

    [Test]
    public void A_later_launch_passes_its_command_on()
    {
        _first!.Listen(_received.Add);
        Assert.That(Send("tinyhand://style/robot"), Is.True);
        Assert.That(NextCommand(), Is.EqualTo("tinyhand://style/robot"));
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
    public void A_command_sent_while_tinyhand_is_still_starting_waits_for_it()
    {
        var sending = Task.Run(() => Send("on"));
        Thread.Sleep(300);
        _first!.Listen(_received.Add);
        Assert.That(NextCommand(), Is.EqualTo("on"));
        Assert.That(sending.Result, Is.True);
    }

    [Test]
    public void Sending_fails_when_nothing_is_listening() =>
        Assert.That(SingleInstance.Send("on", _name, attempts: 1), Is.False);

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
