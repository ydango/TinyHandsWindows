namespace TinyHand.Tests;

/// For tests that need files: a fresh, empty folder for each test, deleted afterwards.
public abstract class TempFolderTests
{
    protected string Dir { get; private set; } = null!;

    [SetUp]
    public void MakeFolder() => Dir = Directory.CreateTempSubdirectory("tinyhand-tests-").FullName;

    [TearDown]
    public void RemoveFolder() => Directory.Delete(Dir, recursive: true);
}
