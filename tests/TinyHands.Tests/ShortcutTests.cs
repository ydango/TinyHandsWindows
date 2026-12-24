using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace TinyHands.Tests;

public class ShortcutTests : AppFolderTests
{
    [TestCase(true, false, false, "Ctrl+Alt+H")]
    [TestCase(false, true, false, "Ctrl+Alt+X")]
    [TestCase(false, false, true, "Ctrl+Alt+Z")]
    [TestCase(true, false, true, "Ctrl+Alt+H", "Ctrl+Alt+Z")]
    [TestCase(true, true, true, "Ctrl+Alt+H", "Ctrl+Alt+X", "Ctrl+Alt+Z")]
    public void Names_only_the_shortcuts_that_are_taken(bool toggle, bool clear, bool undo, params string[] named)
    {
        var news = TakenShortcuts.News(toggle, clear, undo)!;
        Assert.That(new[] { "Ctrl+Alt+H", "Ctrl+Alt+X", "Ctrl+Alt+Z" }.Where(news.Contains), Is.EqualTo(named));
    }

    [Test]
    public void Says_nothing_when_the_shortcuts_work() => Assert.That(TakenShortcuts.News(false, false, false), Is.Null);

    [Test]
    public void Says_it_once_and_again_only_after_it_worked_in_between()
    {
        Assert.That(TakenShortcuts.News(true, false, false), Is.Not.Null);
        Settings.Load(); // the next start
        Assert.That(TakenShortcuts.News(true, false, false), Is.Null, "already told");
        Assert.That(TakenShortcuts.News(false, false, false), Is.Null, "nothing to tell");
        Assert.That(TakenShortcuts.News(true, false, false), Is.Not.Null, "taken again");
    }

    [Test, Apartment(ApartmentState.STA)]
    public void A_shortcut_that_is_taken_is_noticed_until_it_is_free_again()
    {
        const HOT_KEY_MODIFIERS odd = HOT_KEY_MODIFIERS.MOD_CONTROL | HOT_KEY_MODIFIERS.MOD_ALT | HOT_KEY_MODIFIERS.MOD_SHIFT; // with F23, which nothing uses
        using var other = new Hotkeys(_ => { });
        using var ours = new Hotkeys(_ => { });
        Assert.That(other.Register(1, odd, VIRTUAL_KEY.VK_F23), Is.True);
        Assert.That(ours.Register(1, odd, VIRTUAL_KEY.VK_F23), Is.False);
        other.Unregister(1);
        Assert.That(ours.Register(1, odd, VIRTUAL_KEY.VK_F23), Is.True);
        ours.Unregister(1);
    }
}
