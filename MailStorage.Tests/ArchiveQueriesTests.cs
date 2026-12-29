using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class ArchiveQueriesTests
{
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
                    """;

                command.ExecuteNonQuery();
            }

            var query = new ArchiveListQuery { Sort = "sizeBytes", Direction = ascending ? "asc" : "desc", Offset = 1 };
            var page = new ArchiveQueries(database).ListMessages(query);
            var expected = ascending ? new[] { 1L, 4L, 3L } : new[] { 1L, 2L, 3L };
            using (Assert.EnterMultipleScope())
            {
                Assert.That(page.Total, Is.EqualTo(4));
                Assert.That(page.Messages.Select(message => message.Id), Is.EqualTo(expected));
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
