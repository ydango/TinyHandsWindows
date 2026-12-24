namespace TinyHands.Tests;

public class MessagesTests : AppFolderTests
{
    private static string[] TitlesAtStart(bool toggleWorks = true, bool clearWorks = true, bool undoWorks = true) =>
        [.. Messages.Started(toggleWorks, clearWorks, undoWorks).Select(n => n.Title)];

    [Test]
    public void Says_where_it_is_until_the_pointer_has_been_used_once()
    {
        Assert.That(TitlesAtStart(), Is.EqualTo(new[] { "TinyHands is in the tray" }));
        Assert.That(TitlesAtStart(), Has.Length.EqualTo(1), "still not used");
        Messages.PointerOn(escWorks: true);
        Settings.Load(); // the next start
        Assert.That(TitlesAtStart(), Is.Empty);
    }

    [Test]
    public void Says_at_the_start_which_shortcut_is_taken()
    {
        Settings.Current.HintShown = true;
        var notice = Messages.Started(toggleWorks: false, clearWorks: true, undoWorks: true).Single();
        Assert.That(notice.Text, Does.Contain("Ctrl+Alt+H").And.Not.Contain("Ctrl+Alt+X").And.Not.Contain("Ctrl+Alt+Z"));
        Assert.That(notice.Icon, Is.EqualTo(ToolTipIcon.Warning));
    }

    [Test]
    public void A_first_start_with_a_taken_shortcut_says_both() =>
        Assert.That(TitlesAtStart(clearWorks: false), Is.EqualTo(new[] { "TinyHands is in the tray", "Another app is using a TinyHands shortcut" }));

    [Test]
    public void Explains_the_pointer_the_first_time_only()
    {
        var (hint, notice) = Messages.PointerOn(escWorks: true);
        Assert.That(hint!.Text, Does.StartWith("Click to tap").And.EndWith("Esc to exit"));
        Assert.That(notice, Is.Null);
        Assert.That(Messages.PointerOn(escWorks: true), Is.EqualTo(((ToolbarHint?)null, (Notice?)null)));
    }

    [Test]
    public void Explains_the_hand_as_the_mouse_when_it_is_used_that_way()
    {
        Settings.Current.HandAsMouse = true;
        Assert.That(Messages.PointerOn(escWorks: true).Hint!.Text, Does.StartWith("Click as usual · Alt+drag to draw").And.EndWith("Esc to exit"));
        Assert.That(Messages.ClicksGoThrough, Is.EqualTo("Hold Alt to draw"));
    }

    [TestCase(true, true, "Clicks go through · hold Alt to draw · double-tap Shift to tap again")]
    [TestCase(true, false, "Clicks go through")]
    [TestCase(false, true, "Taps · double-tap Shift to click through")]
    [TestCase(false, false, "Taps")]
    public void Mentions_only_the_keys_that_do_something(bool on, bool keysWork, string text)
    {
        Settings.Current.AltClicksThrough = Settings.Current.DoubleShiftClickThrough = keysWork;
        Assert.That(Messages.ClickThrough(on).Text, Is.EqualTo(text));
    }

    [TestCase(false, "Click to tap")]
    [TestCase(true, "Another app is using Esc")]
    public void Says_how_to_turn_it_off_every_time_esc_is_taken(bool usedBefore, string start)
    {
        Settings.Current.HintShown = usedBefore;
        var (hint, notice) = Messages.PointerOn(escWorks: false);
        Assert.That(hint!.Text, Does.StartWith(start).And.EndWith("click ✕ to exit"));
        Assert.That(notice, Is.Null, "the toolbar says it");
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    public void Without_the_toolbar_a_notification_says_that_esc_is_taken(bool escWorks, bool told)
    {
        Settings.Current.ShowToolbar = false;
        Assert.That(Messages.PointerOn(escWorks).Notice != null, Is.EqualTo(told));
    }
}
