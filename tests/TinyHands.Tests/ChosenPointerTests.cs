namespace TinyHands.Tests;

/// What the pointers in the settings turn into, also when one is no longer there.
public class ChosenPointerTests : AppFolderTests
{
    [SetUp]
    public void Rescan() => PointerStyles.Reload();

    [Test]
    public void The_saved_pointer_is_used_and_a_missing_one_falls_back_to_a_hand()
    {
        Settings.Current.Style = "laser";
        Assert.That(Settings.Current.ChosenPointer().Id, Is.EqualTo("laser"));
        Settings.Current.Style = "custom-deleted";
        Assert.That(Settings.Current.ChosenPointer().Id, Is.EqualTo("lavender").Or.EqualTo("classic")); // classic if the art isn't fetched
    }

    [Test]
    public void The_toolbar_shows_the_pinned_pointers_that_still_exist_once_each()
    {
        Settings.Current.Pinned = ["laser", "custom-deleted", "classic", "laser"];
        Assert.That(Settings.Current.PinnedPointers().Select(s => s.Id), Is.EqualTo(new[] { "laser", "classic" }));
    }

    [Test]
    public void The_toolbar_is_never_without_a_hand()
    {
        Settings.Current.Pinned = ["custom-deleted"];
        Assert.That(Settings.Current.PinnedPointers().Any(s => !s.IsLaser), Is.True);
        Assert.That(Settings.Current.PinnedPointers().Any(s => s.IsLaser), Is.True);
    }
}
