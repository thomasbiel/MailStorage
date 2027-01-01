using System.Globalization;
using System.Net;
using System.Net.Sockets;
using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class ArchiveAccountTesterTests
{
    [Test]
    public async Task Clears_Last_Fetch_Error_When_Pop3_Test_Succeeds()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-account-tester-");
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var database = new ArchiveDatabase(Path.Combine(directory.FullName, "archive.sqlite"));
            var store = new ArchiveAccountStore(database);
            var created = store.Create(new ArchiveAccountInput(
                "Privat",
                "pop3",
                IPAddress.Loopback.ToString(),
                ((IPEndPoint)listener.LocalEndpoint).Port,
                "None",
                "fixture",
                null,
                null,
                null)).Account!;
            var failedAt = DateTimeOffset.UtcNow.AddMinutes(-5);
            store.UpdateFetchStatus(created.Id, "No such host is known.", failedAt);
            var credentials = new FixturePop3CredentialStore();
            var tester = new ArchiveAccountTester(store, credentials, new Pop3Connection(credentials));
            var server = new FixturePop3Server(listener, [], supportsUids: true).ServeAsync(timeout.Token);

            var result = await tester.TestAsync(created.Id, timeout.Token);

            var updated = store.GetAccount(created.Id)!;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(result!.Pop3.Status, Is.EqualTo(AccountTestStatus.Ok));
                Assert.That(result.Smtp.Status, Is.EqualTo(AccountTestStatus.NotConfigured));
                Assert.That(updated.LastFetchStatus, Is.Null);
                Assert.That(updated.LastFetchAt,
                    Is.EqualTo(failedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)));
                Assert.That(await server, Does.Contain("QUIT"));
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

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
