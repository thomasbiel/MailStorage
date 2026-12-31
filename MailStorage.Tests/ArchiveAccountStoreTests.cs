using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class ArchiveAccountStoreTests
{
    private DirectoryInfo directory = null!;

    [SetUp]
    public void Create_Test_Directory()
    {
        this.directory = Directory.CreateTempSubdirectory("mailstorage-accounts-");
    }

    [TearDown]
    public void Remove_Test_Directory()
    {
        foreach (var file in this.directory.EnumerateFiles())
        {
            file.Delete();
        }

        this.directory.Delete();
    }

    [Test]
    public void Creates_Updates_And_Deletes_Configured_Accounts()
    {
        var store = this.CreateStore();
        var input = new ArchiveAccountInput(
            "  Arbeit  ",
            "pop3",
            " pop.example.test ",
            995,
            "SslOnConnect",
            "user@example.test",
            "smtp.example.test",
            587,
            "StartTls");

        var (status, created) = store.Create(input);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(status, Is.EqualTo(ArchiveAccountSaveStatus.Saved));
            Assert.That(created!.DisplayName, Is.EqualTo("Arbeit"));
            Assert.That(created.Pop3Host, Is.EqualTo("pop.example.test"));
            Assert.That(created.Pop3Port, Is.EqualTo(995));
            Assert.That(created.Pop3UserName, Is.EqualTo("user@example.test"));
            Assert.That(created.Pop3RetentionMonths, Is.EqualTo(3));
            Assert.That(created.Pop3PollIntervalMinutes, Is.EqualTo(15));
            Assert.That(created.SmtpHost, Is.EqualTo("smtp.example.test"));
            Assert.That(created.SmtpPort, Is.EqualTo(587));
            Assert.That(store.GetFetchAccounts().Select(account => account.Id), Is.EqualTo(new[] { created.Id }));
            Assert.That(store.GetOutgoingAccount()!.Id, Is.EqualTo(created.Id));
        }

        var duplicate = store.Create(input with { DisplayName = "Doppelt" });
        Assert.That(duplicate.Status, Is.EqualTo(ArchiveAccountSaveStatus.Conflict));
        Assert.That(store.Update(created.Id, input with { Pop3RetentionMonths = 6 }).Account!.Pop3RetentionMonths,
            Is.EqualTo(6));
        Assert.That(store.Update(created.Id, input).Account!.Pop3RetentionMonths, Is.EqualTo(6));
        Assert.That(store.Update(created.Id, input with { Pop3RetentionMonths = 0 }).Account!.Pop3RetentionMonths,
            Is.Null);
        Assert.That(store.Update(created.Id, input).Account!.Pop3RetentionMonths, Is.Null);
        Assert.That(store.Update(created.Id, input with { Pop3PollIntervalMinutes = 5 }).Account!.Pop3PollIntervalMinutes,
            Is.EqualTo(5));
        Assert.That(store.Update(created.Id, input).Account!.Pop3PollIntervalMinutes, Is.EqualTo(5));

        var updated = store.Update(created.Id, new ArchiveAccountInput(
            "Archiv",
            "archive",
            null,
            null,
            null,
            null,
            null,
            null,
            null));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(updated.Status, Is.EqualTo(ArchiveAccountSaveStatus.Saved));
            Assert.That(updated.Account!.AccountType, Is.EqualTo("archive"));
            Assert.That(updated.Account.Pop3Host, Is.Null);
            Assert.That(updated.Account.Pop3RetentionMonths, Is.Null);
            Assert.That(updated.Account.Pop3PollIntervalMinutes, Is.Null);
            Assert.That(store.GetFetchAccounts(), Is.Empty);
            Assert.That(store.GetOutgoingAccount(), Is.Null);
            Assert.That(store.Update(9999, input).Status, Is.EqualTo(ArchiveAccountSaveStatus.NotFound));
        }

        Assert.That(store.Delete(created.Id), Is.True);
        Assert.That(store.Delete(created.Id), Is.False);
        Assert.That(store.GetAll(), Is.Empty);
    }

    [Test]
    public void Rejects_Invalid_Account_Data()
    {
        var store = this.CreateStore();
        var valid = new ArchiveAccountInput(
            "Privat",
            "pop3",
            "pop.example.test",
            995,
            "SslOnConnect",
            "user@example.test",
            "smtp.example.test",
            587,
            "StartTls");
        var invalidInputs = new[]
        {
            valid with { DisplayName = " " },
            valid with { AccountType = "imap" },
            valid with { Pop3Host = " " },
            valid with { Pop3Host = "bad host" },
            valid with { Pop3Port = 0 },
            valid with { Pop3Port = 70000 },
            valid with { Pop3RetentionMonths = -1 },
            valid with { Pop3RetentionMonths = 1201 },
            valid with { Pop3PollIntervalMinutes = -1 },
            valid with { Pop3PollIntervalMinutes = 0 },
            valid with { Pop3SocketOptions = "Auto" },
            valid with { Pop3UserName = "bad\nuser" },
            valid with { SmtpHost = "bad host" },
            valid with { SmtpPort = 0 },
            valid with { SmtpSocketOptions = "Auto" }
        };

        using (Assert.EnterMultipleScope())
        {
            foreach (var input in invalidInputs)
            {
                Assert.That(store.Create(input).Status, Is.EqualTo(ArchiveAccountSaveStatus.Invalid));
            }

            Assert.That(store.GetAll(), Is.Empty);
        }
    }

    private ArchiveAccountStore CreateStore()
    {
        var database = new ArchiveDatabase(Path.Combine(this.directory.FullName, "archive.sqlite"));
        return new ArchiveAccountStore(database);
    }
}
