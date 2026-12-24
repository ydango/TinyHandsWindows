using System.Diagnostics;
using Helper = TinyHandsHelper.Program;

namespace TinyHands.Tests;

/// The helper that restores the cursor, without touching the real one. <see cref="CrashTests"/> kills the real TinyHands.
public class CursorGuardTests
{
    private static readonly string HelperExe = Path.Combine(AppContext.BaseDirectory, "TinyHandsHelper.exe");
    private int _restored;

    [SetUp]
    public void Fresh() => _restored = 0;

    private int RunHelper(params string[] args) => Helper.Run(args, () => Interlocked.Increment(ref _restored));

    [Test]
    public void Restores_the_cursor_once_the_app_is_killed_and_not_before()
    {
        using var app = StartSomething();
        try
        {
            var helper = Task.Run(() => RunHelper($"{app.Id}"));
            Assert.That(helper.Wait(500), Is.False, "it waits");
            Assert.That(_restored, Is.Zero);
            app.Kill();
            Assert.That(helper.Wait(10000), Is.True, "it ends too");
            Assert.That(helper.Result, Is.Zero);
            Assert.That(_restored, Is.EqualTo(1));
        }
        finally
        {
            if (!app.HasExited) app.Kill();
        }
    }

    [Test]
    public void Restores_the_cursor_even_if_the_app_ended_before_it_could_look()
    {
        using var app = StartSomething();
        app.Kill();
        app.WaitForExit();
        RunHelper($"{app.Id}");
        Assert.That(_restored, Is.EqualTo(1));
    }

    [Test]
    public void Does_nothing_without_the_id_of_a_process()
    {
        foreach (string[] args in new string[][] { [], [""], ["x"], ["-1"], ["1234", "5678"] })
        {
            Assert.That(RunHelper(args), Is.EqualTo(1), string.Join(' ', args));
        }
        Assert.That(_restored, Is.Zero);
    }

    [Test]
    public void The_real_helper_is_next_to_the_app_and_starts()
    {
        using var helper = Process.Start(new ProcessStartInfo(HelperExe) { UseShellExecute = false })!;
        Assert.That(helper.WaitForExit(15000), Is.True);
        Assert.That(helper.ExitCode, Is.EqualTo(1), "it was told no process, so it leaves the cursor alone");
    }

    [Test]
    public void Task_manager_shows_the_two_programs_under_different_names()
    {
        var app = FileVersionInfo.GetVersionInfo(Path.Combine(AppContext.BaseDirectory, "TinyHands.exe"));
        var helper = FileVersionInfo.GetVersionInfo(HelperExe);
        Assert.Multiple(() =>
        {
            Assert.That(app.FileDescription, Is.EqualTo("TinyHands"));
            Assert.That(helper.FileDescription, Is.EqualTo("TinyHands helper"));
            Assert.That(helper.FileVersion, Is.EqualTo(app.FileVersion));
            Assert.That(helper.CompanyName, Is.EqualTo(app.CompanyName));
        });
    }

    [Test]
    public void The_tests_never_start_it_for_themselves() => Assert.That(CursorGuard.Exe, Is.Null);

    /// A program that does nothing for a minute.
    private static Process StartSomething() =>
        Process.Start(new ProcessStartInfo("ping", "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
}
