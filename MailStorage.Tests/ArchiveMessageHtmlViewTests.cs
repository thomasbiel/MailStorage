using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class ArchiveMessageHtmlViewTests
{
    [Test]
    public void Renders_Html_Body_From_The_Original_Mail()
    {
        var mime = """
            From: Ada <ada@example.test>
            To: test@example.test
            Subject: Test
            MIME-Version: 1.0
            Content-Type: text/html; charset=utf-8

            <p>Hallo <strong>Welt</strong></p>
            """u8.ToArray();

        var html = ArchiveMessageHtmlView.Render(
            new ArchiveMessageDocument("Betreff", "Fallback", mime),
            CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(html, Does.Contain("<p>Hallo <strong>Welt</strong></p>"));
            Assert.That(html, Does.Contain("<title>Betreff</title>"));
            Assert.That(html, Does.Contain("<base target=\"_blank\">"));
        }
    }

    [Test]
    public void Renders_Complete_Html_Documents_With_Base_Target()
    {
        var mime = """
            From: Ada <ada@example.test>
            MIME-Version: 1.0
            Content-Type: text/html; charset=utf-8

            <!DOCTYPE html><html><head><title>Mail</title></head><body>Text</body></html>
            """u8.ToArray();
        var html = ArchiveMessageHtmlView.Render(
            new ArchiveMessageDocument("Betreff", "Fallback", mime),
            CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(html, Does.Contain("<head><base target=\"_blank\"><title>Mail</title></head>"));
            Assert.That(html, Does.Not.Contain("<title>Betreff</title>"));
        }
    }

    [Test]
    public void Falls_Back_To_Escaped_Plain_Text_Without_Html()
    {
        var html = ArchiveMessageHtmlView.Render(
            new ArchiveMessageDocument("Betreff", "Zeile 1 <script>alert(1)</script>", null),
            CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(html, Does.Contain("<pre class=\"plain-text\">Zeile 1 &lt;script&gt;alert(1)&lt;/script&gt;</pre>"));
            Assert.That(html, Does.Not.Contain("<script>alert(1)</script>"));
        }
    }

    [Test]
    public void Reads_Message_Document_With_Original_And_Text_Fallback()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-html-view-");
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
                        (1, 1, randomblob(32), 'Mit HTML', '', '', '2026-01-01', 'Fallback'),
                        (2, 1, randomblob(32), 'Nur Text', '', '', '2026-01-01', 'Text & Zeichen');
                    INSERT INTO message_raw (account_id, message_id, mime)
                    VALUES (1, 1, $mime);
                    """;
                command.Parameters.AddWithValue(
                    "$mime",
                    "Content-Type: text/html\r\n\r\n<p>Hallo</p>"u8.ToArray());
                command.ExecuteNonQuery();
            }

            var archive = new ArchiveQueries(database);
            var withHtml = archive.GetMessageDocument(1)!;
            var textOnly = archive.GetMessageDocument(2)!;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(withHtml.Subject, Is.EqualTo("Mit HTML"));
                Assert.That(withHtml.BodyText, Is.EqualTo("Fallback"));
                Assert.That(withHtml.Mime, Is.Not.Empty);
                Assert.That(textOnly.Mime, Is.Null);
                Assert.That(textOnly.BodyText, Is.EqualTo("Text & Zeichen"));
                Assert.That(archive.GetMessageDocument(999), Is.Null);
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
