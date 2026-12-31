using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class ArchiveListQueryTests
{
    [TestCase("inbox", 1)]
    [TestCase("sent", 2)]
    [TestCase("trash", 3)]
    public void Reads_The_Folder_Type_Used_In_Browser_Urls(string value, int expected)
    {
        var query = new ArchiveListQuery { SystemFolder = value };

        Assert.That(query.TryGetSystemFolderType(out var type), Is.True);
        Assert.That(type, Is.EqualTo((FolderType)expected));
    }

    [TestCase("Papierkorb")]
    [TestCase("custom")]
    public void Rejects_Labels_And_Non_System_Types(string value)
    {
        var query = new ArchiveListQuery { SystemFolder = value };

        Assert.That(query.TryGetSystemFolderType(out _), Is.False);
    }
}
