using System.Text.Json;

namespace TinyHands.Tests;

/// Scripts read this file, so its names and values are a promise: see "Automation" in the README.
public class StateFileTests : AppFolderTests
{
    private static readonly PointerStyle Laser = PointerStyles.Find("laser")!;
    private static readonly PointerStyle Classic = PointerStyles.Find("classic")!;

    private static JsonElement Read() => JsonDocument.Parse(File.ReadAllText(StateFile.FilePath)).RootElement;

    [Test]
    public void Says_what_tinyhands_is_doing()
    {
        StateFile.Write(on: true, Laser, sound: false, clickThrough: true);
        var state = Read();
        Assert.Multiple(() =>
        {
            Assert.That(state.EnumerateObject().Select(p => p.Name),
                Is.EquivalentTo(new[] { "pid", "on", "style", "sound", "clickThrough", "pen", "styles" }));
            Assert.That(state.GetProperty("pid").GetInt32(), Is.EqualTo(Environment.ProcessId));
            Assert.That(state.GetProperty("on").GetBoolean(), Is.True);
            Assert.That(state.GetProperty("style").GetString(), Is.EqualTo("laser"));
            Assert.That(state.GetProperty("sound").GetBoolean(), Is.False);
            Assert.That(state.GetProperty("clickThrough").GetBoolean(), Is.True);
        });
    }

    [TestCase(false, "line")]
    [TestCase(true, "highlighter")]
    public void Says_which_pen_is_selected(bool highlighter, string pen)
    {
        Settings.Current.Highlighter = highlighter;
        StateFile.Write(false, Classic, true, false);
        Assert.That(Read().GetProperty("pen").GetString(), Is.EqualTo(pen));
    }

    [Test]
    public void Lists_every_pointer()
    {
        StateFile.Write(false, Classic, true, false);
        var styles = Read().GetProperty("styles").EnumerateArray()
            .ToDictionary(s => s.GetProperty("id").GetString()!, s => (Name: s.GetProperty("name").GetString(), Type: s.GetProperty("type").GetString()));
        Assert.Multiple(() =>
        {
            Assert.That(styles.Keys, Is.EquivalentTo(PointerStyles.All.Select(s => s.Id)));
            Assert.That(styles["classic"], Is.EqualTo(("Classic", "hand")));
            Assert.That(styles["laser"], Is.EqualTo(("Laser dot", "laser")));
        });
    }

    [Test]
    public void Writing_again_replaces_the_old_state()
    {
        StateFile.Write(on: true, Laser, true, false);
        StateFile.Write(on: false, Classic, true, false);
        Assert.That(Read().GetProperty("on").GetBoolean(), Is.False);
        Assert.That(Read().GetProperty("style").GetString(), Is.EqualTo("classic"));
    }

    [Test]
    public void Delete_removes_it_and_can_be_repeated()
    {
        StateFile.Write(true, Laser, true, false);
        StateFile.Delete();
        Assert.That(File.Exists(StateFile.FilePath), Is.False);
        Assert.DoesNotThrow(StateFile.Delete);
    }

    [Test]
    public void A_script_holding_the_file_open_does_not_crash_tinyhands()
    {
        StateFile.Write(true, Laser, true, false);
        using var script = new FileStream(StateFile.FilePath, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.DoesNotThrow(() => StateFile.Write(false, Classic, true, false));
        Assert.DoesNotThrow(StateFile.Delete);
    }

    [Test]
    public void A_folder_that_cannot_be_made_does_not_crash_tinyhands()
    {
        BlockTheFolder();
        Assert.DoesNotThrow(() => StateFile.Write(true, Laser, true, false));
        Assert.DoesNotThrow(StateFile.Delete);
    }

    [Test]
    public void A_hand_of_the_users_own_is_listed_as_custom()
    {
        var hands = Directory.CreateDirectory(PointerStyles.CustomDirectory).FullName;
        File.WriteAllText(Path.Combine(hands, "Mine.png"), "");
        PointerStyles.Reload();
        try
        {
            StateFile.Write(false, Classic, true, false);
            var mine = Read().GetProperty("styles").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "custom-mine");
            Assert.That(mine.GetProperty("type").GetString(), Is.EqualTo("custom"));
        }
        finally
        {
            Directory.Delete(hands, recursive: true);
            PointerStyles.Reload();
        }
    }

    [Test]
    public void An_update_is_not_lost_while_a_script_reads_the_file()
    {
        StateFile.Write(on: false, Settings.Current.ChosenPointer(), sound: true, clickThrough: false);
        var reader = new FileStream(StateFile.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var closing = Task.Run(() =>
        {
            Thread.Sleep(30);
            reader.Dispose();
        });
        StateFile.Write(on: true, Settings.Current.ChosenPointer(), sound: true, clickThrough: false);
        closing.Wait();
        Assert.That(File.ReadAllText(StateFile.FilePath), Does.Contain("\"on\": true"));
    }
}
