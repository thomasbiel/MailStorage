using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class ArchiveAccountTesterTests
{
    [Test]
    public async Task Reports_Not_Configured_For_Archive_Account_And_Missing_Account()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-account-tester-");
        try
        {
            var database = new ArchiveDatabase(Path.Combine(directory.FullName, "archive.sqlite"));
            var store = new ArchiveAccountStore(database);
            var credentials = new FixturePop3CredentialStore();
            var tester = new ArchiveAccountTester(store, credentials, new Pop3Connection(credentials));
            var archive = store.Create(new ArchiveAccountInput(
                "Archiv",
                "archive",
                null,
                null,
                null,
                null,
                null,
                null,
                null)).Account!;

            var result = await tester.TestAsync(archive.Id, CancellationToken.None);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(result!.Pop3.Status, Is.EqualTo(AccountTestStatus.NotConfigured));
                Assert.That(result.Smtp.Status, Is.EqualTo(AccountTestStatus.NotConfigured));
                Assert.That(await tester.TestAsync(9999, CancellationToken.None), Is.Null);
            }
        }
        finally
        {
            foreach (var file in directory.EnumerateFiles())
            {
                file.Delete();
            }

            directory.Delete();
        }
    }
}
