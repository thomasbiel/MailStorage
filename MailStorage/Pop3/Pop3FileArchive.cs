using System.Security.Cryptography;
using System.Text;

namespace MailStorage;

internal sealed class Pop3FileArchive
{
    private const string MessageFileExtension = ".eml";
    private const string TemporaryFileExtension = ".tmp";
    private readonly string mailboxPath;

    public Pop3FileArchive(string storagePath, Pop3ConnectionSettings settings)
    {
        this.MailboxKey = ComputeMailboxKey(settings);
        this.mailboxPath = Path.Combine(storagePath, this.MailboxKey);
    }

    public static string ComputeMailboxKey(Pop3ConnectionSettings settings)
    {
        return ComputeMailboxKey(settings.Host, settings.Port, settings.UserName);
    }

    public static string ComputeMailboxKey(string host, int port, string userName)
    {
        return HashText($"{host.ToLowerInvariant()}\n{port}\n{userName}");
    }

    public string MailboxKey { get; }

    public void EnsureDirectoryExists()
    {
        Directory.CreateDirectory(this.mailboxPath);
    }

    public string? FindByUid(string? uid)
    {
        if (uid is null) return null;

        var path = this.GetUidPath(uid);
        return File.Exists(path) ? path : null;
    }

    public async Task<string> SaveMessageAsync(
        Stream message,
        string? uid,
        CancellationToken cancellationToken)
    {
        var temporaryPath = Path.Combine(this.mailboxPath, $"{Guid.NewGuid():N}{TemporaryFileExtension}");
        var messagePath = uid is null ? null : this.GetUidPath(uid);
        try
        {
            await using (var file = new FileStream(temporaryPath, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous
            }))
            {
                await message.CopyToAsync(file, cancellationToken);
                if (messagePath is null)
                {
                    file.Position = 0;
                    var hash = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellationToken));
                    messagePath = Path.Combine(this.mailboxPath, $"content-{hash}{MessageFileExtension}");
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, messagePath);
            return messagePath;
        }
        catch (IOException) when (messagePath is not null && File.Exists(messagePath))
        {
            return messagePath;
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    private string GetUidPath(string uid)
    {
        return Path.Combine(this.mailboxPath, $"uid-{HashText(uid)}{MessageFileExtension}");
    }

    private static string HashText(string value)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
}
