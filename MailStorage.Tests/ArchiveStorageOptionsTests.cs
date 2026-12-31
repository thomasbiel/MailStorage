using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class ArchiveStorageOptionsTests
{
    [Test]
    public void Resolves_Storage_Path_Using_Content_Root_Only_For_Relative_Paths([Values] bool absolute)
    {
        var root = Path.GetFullPath(Path.GetTempPath());
        var contentRoot = Path.Combine(root, "mailstorage-test-app");
        var expected = Path.Combine(absolute ? root : contentRoot, "MailArchive");
        var options = new ArchiveStorageOptions { StoragePath = absolute ? expected : "MailArchive" };

        Assert.That(options.ResolveStoragePath(contentRoot), Is.EqualTo(expected));
    }
}
