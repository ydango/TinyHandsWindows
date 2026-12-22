namespace TinyHands.Tests;

public class AppPackageTests
{
    private const string AppData = @"C:\Users\me\AppData\Roaming", LocalAppData = @"C:\Users\me\AppData\Local";

    [Test]
    public void The_tests_do_not_run_from_a_package() => Assert.That(AppPackage.IsPackaged, Is.False);

    [Test]
    public void An_unzipped_TinyHands_keeps_its_files_in_AppData() =>
        Assert.That(AppPackage.DataFolderFor(null, AppData, LocalAppData), Is.EqualTo(@"C:\Users\me\AppData\Roaming\TinyHands"));

    [Test]
    public void A_packaged_TinyHands_keeps_its_files_in_the_folder_Windows_gives_it() =>
        Assert.That(AppPackage.DataFolderFor("TinyHands.Test_1a2b3c", AppData, LocalAppData),
            Is.EqualTo(@"C:\Users\me\AppData\Local\Packages\TinyHands.Test_1a2b3c\LocalState"));
}
