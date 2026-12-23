namespace TinyHands.Tests;

public class PassThroughAreasTests
{
    private static readonly Rectangle Toolbar = new(100, 900, 400, 50), SettingsWindow = new(600, 100, 300, 500);

    private readonly List<Rectangle[]> _told = [];
    private PassThroughAreas _areas = null!;

    [SetUp]
    public void Start()
    {
        _told.Clear();
        _areas = new PassThroughAreas(_told.Add);
    }

    [Test]
    public void Follows_our_own_windows_as_they_open_move_and_close()
    {
        _areas.SetOwnWindows([Toolbar]);
        _areas.SetOwnWindows([Toolbar, SettingsWindow]);
        _areas.SetOwnWindows([]);
        Assert.That(_told, Is.EqualTo(new Rectangle[][] { [Toolbar], [Toolbar, SettingsWindow], [] }));
    }

    [Test]
    public void Says_nothing_when_nothing_has_moved()
    {
        _areas.SetOwnWindows([Toolbar]);
        _areas.SetOwnWindows([Toolbar]);
        Assert.That(_told, Has.Count.EqualTo(1));
    }

    [Test]
    public void Finds_the_real_taskbar_and_keeps_it_when_our_windows_change()
    {
        _areas.FindTaskbars();
        if (_told.Count == 0) Assert.Ignore("there is no taskbar here");
        var taskbars = _told[^1];
        Assert.That(taskbars, Has.All.Matches<Rectangle>(t => t.Width > 0 && t.Height > 0));

        _areas.SetOwnWindows([Toolbar]);
        Assert.That(_told[^1], Is.EqualTo(taskbars.Append(Toolbar)));
        _areas.SetOwnWindows([]);
        Assert.That(_told[^1], Is.EqualTo(taskbars));
    }
}
