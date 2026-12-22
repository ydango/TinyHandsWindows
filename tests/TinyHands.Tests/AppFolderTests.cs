namespace TinyHands.Tests;

/// For tests of the files TinyHands writes: each test gets its own settings folder, which doesn't exist yet.
public abstract class AppFolderTests : TempFolderTests
{
    private string _before = null!;

    [SetUp]
    public void UseOwnFolder()
    {
        _before = Settings.Directory;
        Settings.Directory = Path.Combine(Dir, "TinyHands");
        TestSetup.Reset();
    }

    [TearDown]
    public void PutFolderBack()
    {
        Settings.Directory = _before;
        TestSetup.Reset();
    }

    protected static string InAppFolder(string file) => Path.Combine(Settings.Directory, file);

    /// Makes every write fail: the folder's name is already taken by a file.
    protected static void BlockTheFolder() => File.WriteAllText(Settings.Directory, "in the way");
}
