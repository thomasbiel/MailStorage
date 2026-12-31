using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class ArchiveQueriesTests
{
    [Test]
    public void Finds_Subject_Substrings_Case_Insensitively()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-subject-search-");
        try
        {
            var database = new ArchiveDatabase(Path.Combine(directory.FullName, "archive.sqlite"));
            using (var connection = database.OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    INSERT INTO accounts (id, display_name, account_type) VALUES (1, 'Archiv', 'archive');
                    INSERT INTO messages (
                        id, account_id, content_fingerprint, subject, sender, recipients, archived_at, body_text
                    ) VALUES
                        (1, 1, randomblob(32), 'Ihre Jahresrechnung ist da', '', '', '2026-01-01', 'Text'),
                        (2, 1, randomblob(32), 'Proformarechnung 132185', '', '', '2026-01-01', 'Text'),
                        (3, 1, randomblob(32), 'Unabhängige Nachricht', '', '', '2026-01-01', 'Text');
                    """;
                command.ExecuteNonQuery();
            }

            var archive = new ArchiveQueries(database);
            var lower = archive.ListMessages(new ArchiveListQuery { Search = "rechnung" });
            var upper = archive.ListMessages(new ArchiveListQuery { Search = "RECHNUNG" });
            using (Assert.EnterMultipleScope())
            {
                Assert.That(lower.Total, Is.EqualTo(2));
                Assert.That(lower.Messages.Select(message => message.Id), Is.EquivalentTo(new[] { 1L, 2L }));
                Assert.That(upper.Total, Is.EqualTo(2));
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

    [Test]
    public void Sorts_By_Original_Mail_Size_Before_Paging_With_Missing_Sizes_Last([Values] bool ascending)
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-size-order-");
        try
        {
            var database = new ArchiveDatabase(Path.Combine(directory.FullName, "archive.sqlite"));
            using (var connection = database.OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    INSERT INTO accounts (id, display_name, account_type) VALUES (1, 'Archiv', 'archive');
                    INSERT INTO messages (
                        id, account_id, content_fingerprint, subject, sender, recipients, archived_at, body_text
                    ) VALUES
                        (1, 1, randomblob(32), 'Erste große Mail', '', '', '2026-01-01', ''),
                        (2, 1, randomblob(32), 'Kleine Mail', '', '', '2026-01-02', ''),
                        (3, 1, randomblob(32), 'Ohne Größe', '', '', '2026-01-03', ''),
                        (4, 1, randomblob(32), 'Zweite große Mail', '', '', '2026-01-04', '');
                    INSERT INTO message_raw (account_id, message_id, mime) VALUES
                        (1, 1, zeroblob(2400)), (1, 2, zeroblob(800)), (1, 4, zeroblob(2400));
                    INSERT INTO message_attachment_index (message_id) VALUES (2);
                    INSERT INTO message_attachments (message_id, attachment_id, file_name) VALUES (2, 1, 'Beispiel.zip');
                    """;

                command.ExecuteNonQuery();
            }

            var archive = new ArchiveQueries(database);
            var query = new ArchiveListQuery
            {
                Sort = "sizeBytes",
                Direction = ascending ? "asc" : "desc",
                Offset = 1,
                Limit = 2
            };
            var page = archive.ListMessages(query);
            var expected = ascending ? new[] { 1L, 4L } : new[] { 1L, 2L };
            var attachmentsPage = archive.ListMessages(new ArchiveListQuery
            {
                Sort = "hasAttachments",
                Direction = ascending ? "asc" : "desc",
                Limit = 1
            });

            using (Assert.EnterMultipleScope())
            {
                Assert.That(page.Total, Is.EqualTo(4));
                Assert.That(page.Messages.Select(message => message.Id), Is.EqualTo(expected));
                Assert.That(attachmentsPage.Total, Is.EqualTo(4));
                Assert.That(attachmentsPage.Messages.Single().HasAttachments, Is.EqualTo(!ascending));
                Assert.That(archive.GetMessage(2)!.Message.HasAttachments, Is.True);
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

    [Test]
    public void Changes_Marked_Messages_Together_And_Rolls_Back_When_A_Mail_Is_Missing()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-batch-");
        try
        {
            var database = new ArchiveDatabase(Path.Combine(directory.FullName, "archive.sqlite"));
            using (var connection = database.OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    INSERT INTO accounts (id, display_name, account_type) VALUES (1, 'Archiv', 'archive');
                    INSERT INTO messages (
                        id, account_id, content_fingerprint, subject, sender, recipients, archived_at, body_text
                    ) VALUES
                        (1, 1, randomblob(32), 'Erste', '', '', '2026-01-01', ''),
                        (2, 1, randomblob(32), 'Zweite', '', '', '2026-01-02', ''),
                        (3, 1, randomblob(32), 'Dritte', '', '', '2026-01-03', '');
                    """;

                command.ExecuteNonQuery();
            }

            var archive = new ArchiveQueries(database);
            var target = archive.GetFolders().Single(folder => folder.Type == FolderType.Sent);
            Assert.That(archive.MoveToFolder([1, 99], target.Id), Is.False);
            Assert.That(archive.GetMessage(1)!.FolderType, Is.EqualTo(FolderType.Inbox));
            Assert.That(archive.SetRead([1, 99], true), Is.False);
            Assert.That(archive.GetMessage(1)!.Message.IsRead, Is.False);

            Assert.That(archive.MoveToFolder([1, 2], target.Id), Is.True);
            Assert.That(archive.MoveToFolder([1, 2], target.Id), Is.True);
            Assert.That(archive.SetRead([1, 2], true), Is.True);
            Assert.That(archive.SetRead([1, 2], true), Is.True);
            var moved = archive.ListMessages(new ArchiveListQuery { FolderId = target.Id }).Messages;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(moved.Select(message => message.Id), Is.EquivalentTo(new[] { 1L, 2L }));
                Assert.That(moved.All(message => message.IsRead), Is.True);
                Assert.That(archive.GetMessage(3)!.Message.IsRead, Is.False);
            }

            Assert.That(archive.SetRead([1, 2], false), Is.True);
            Assert.That(archive.ListMessages(new ArchiveListQuery { FolderId = target.Id }).Messages
                .All(message => !message.IsRead), Is.True);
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
