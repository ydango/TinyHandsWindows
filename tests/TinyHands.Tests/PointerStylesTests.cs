namespace TinyHands.Tests;

public class PointerStylesTests : AppFolderTests
{
    [SetUp]
    public void Rescan() => PointerStyles.Reload();

    [TearDown]
    public void ForgetTheseHands()
    {
        if (Directory.Exists(PointerStyles.CustomDirectory)) Directory.Delete(PointerStyles.CustomDirectory, recursive: true);
        PointerStyles.Reload();
    }

    private static void AddHands(params string[] files)
    {
        Directory.CreateDirectory(PointerStyles.CustomDirectory);
        foreach (var file in files) File.WriteAllText(Path.Combine(PointerStyles.CustomDirectory, file), "");
    }

    private static string[] CustomIds => [.. PointerStyles.All.Where(s => s.Kind == StyleKind.Custom).Select(s => s.Id)];

    [Test]
    public void Pictures_in_the_hands_folder_become_pointers_in_name_order()
    {
        AddHands("Zebra.png", "apple.png", "notes.txt");
        Assert.That(CustomIds, Is.EqualTo(new[] { "custom-apple", "custom-zebra" }));
        var zebra = PointerStyles.Find("custom-zebra")!;
        Assert.That(zebra.Title, Is.EqualTo("Zebra"));
        Assert.That(zebra.ImagePath, Is.EqualTo(Path.Combine(PointerStyles.CustomDirectory, "Zebra.png")));
    }

    [Test]
    public void New_pictures_appear_after_a_reload()
    {
        Assert.That(CustomIds, Is.Empty);
        AddHands("new.png");
        Assert.That(CustomIds, Is.Empty, "the list is kept until then");
        PointerStyles.Reload();
        Assert.That(CustomIds, Is.EqualTo(new[] { "custom-new" }));
    }

    [Test]
    public void Classic_comes_first_and_the_laser_last()
    {
        AddHands("mine.png");
        Assert.That(PointerStyles.All[0].Id, Is.EqualTo("classic"));
        Assert.That(PointerStyles.All[^1].Id, Is.EqualTo("laser"));
        Assert.That(PointerStyles.All[^1].IsLaser, Is.True);
    }

    [Test]
    public void Every_fetched_hand_is_listed_with_its_own_ink_colour()
    {
        var fetched = Directory.Exists(PointerStyles.AssetsDirectory) ? Directory.GetFiles(PointerStyles.AssetsDirectory, "hand_*.png") : [];
        if (fetched.Length == 0) Assert.Ignore("hand pictures not fetched; run scripts/fetch-assets.ps1");
        Assert.That(PointerStyles.All.Select(s => s.ImagePath).OfType<string>(), Is.EquivalentTo(fetched));
        Assert.That(PointerStyles.Find("plush")!.Ink, Is.EqualTo(Color.FromArgb(0x2F, 0x86, 0xF0)));
    }

    [Test]
    public void The_saved_pointer_is_used_and_a_missing_one_falls_back_to_a_hand()
    {
        Settings.Current.Style = "laser";
        Assert.That(PointerStyles.Saved.Id, Is.EqualTo("laser"));
        Settings.Current.Style = "custom-deleted";
        Assert.That(PointerStyles.Saved.Id, Is.EqualTo("lavender").Or.EqualTo("classic")); // classic if the art isn't fetched
    }

    [Test]
    public void The_toolbar_shows_the_pinned_pointers_that_still_exist_once_each()
    {
        Settings.Current.Pinned = ["laser", "custom-deleted", "classic", "laser"];
        Assert.That(PointerStyles.Pinned.Select(s => s.Id), Is.EqualTo(new[] { "laser", "classic" }));
    }

    [Test]
    public void The_toolbar_is_never_without_a_hand()
    {
        Settings.Current.Pinned = ["custom-deleted"];
        Assert.That(PointerStyles.Pinned.Any(s => !s.IsLaser), Is.True);
        Assert.That(PointerStyles.Pinned.Any(s => s.IsLaser), Is.True);
    }
}
