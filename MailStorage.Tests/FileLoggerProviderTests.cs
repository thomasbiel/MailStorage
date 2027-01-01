using Microsoft.Extensions.Logging;
using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class FileLoggerProviderTests
{
    private DirectoryInfo directory = null!;

    [SetUp]
    public void Create_Test_Directory()
    {
        this.directory = Directory.CreateTempSubdirectory("mailstorage-logging-");
    }

    [TearDown]
    public void Remove_Test_Directory()
    {
        this.directory.Delete(recursive: true);
    }

    [Test]
    public void Writes_Filtered_Entries_And_Exceptions_To_The_Log_File()
    {
        var logPath = Path.Combine(this.directory.FullName, "logs", FileLoggerProvider.DefaultLogFileName);
        using (var provider = new FileLoggerProvider(logPath))
        using (var factory = LoggerFactory.Create(builder =>
        {
            builder.AddProvider(provider);
            builder.SetMinimumLevel(LogLevel.Warning);
        }))
        {
            var logger = factory.CreateLogger("MailStorage.Test");
            logger.LogInformation("Ignored {Value}", "entry");
            logger.LogWarning(new EventId(7, "Fetch"), "Fetch failed for {Account}", "Privat");
            try
            {
                throw new InvalidOperationException("boom");
            }
            catch (InvalidOperationException exception)
            {
                logger.LogError(exception, "Unexpected failure");
            }
        }

        var content = File.ReadAllText(logPath);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(content, Does.Not.Contain("Ignored"));
            Assert.That(content, Does.Contain("[Warning] MailStorage.Test[Fetch 7]: Fetch failed for Privat"));
            Assert.That(content, Does.Contain("[Error] MailStorage.Test: Unexpected failure"));
            Assert.That(content, Does.Contain("InvalidOperationException: boom"));
        }
    }

    [Test]
    public void Rotates_Log_Files_And_Removes_The_Oldest_Archive()
    {
        var logPath = Path.Combine(this.directory.FullName, FileLoggerProvider.DefaultLogFileName);
        var options = new FileLoggerOptions { MaxFileSizeBytes = 220, RetainedFileCount = 2 };
        using (var provider = new FileLoggerProvider(logPath, options))
        using (var factory = LoggerFactory.Create(builder => builder.AddProvider(provider)))
        {
            var logger = factory.CreateLogger("Rotation");
            for (var index = 0; index < 4; index++)
            {
                logger.LogInformation("Entry {Index} {Padding}", index, new string('x', 80));
            }
        }

        var archiveDirectory = this.directory.FullName;
        var active = File.ReadAllText(logPath);
        var newestArchive = File.ReadAllText(Path.Combine(archiveDirectory, "mailstorage.1.log"));
        var oldestArchive = File.ReadAllText(Path.Combine(archiveDirectory, "mailstorage.2.log"));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(active, Does.Contain("Entry 3 "));
            Assert.That(newestArchive, Does.Contain("Entry 2 "));
            Assert.That(oldestArchive, Does.Contain("Entry 1 "));
            Assert.That(oldestArchive, Does.Not.Contain("Entry 0 "));
            Assert.That(File.Exists(Path.Combine(archiveDirectory, "mailstorage.3.log")), Is.False);
        }
    }
}
