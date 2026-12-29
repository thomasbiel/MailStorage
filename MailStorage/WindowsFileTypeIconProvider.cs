using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Caching.Memory;

namespace MailStorage;

[SupportedOSPlatform("windows")]
internal sealed class WindowsFileTypeIconProvider(ILogger<WindowsFileTypeIconProvider> logger)
    : IFileTypeIconProvider, IDisposable
{
    private const int IconSize = 16;
    private const int MaxExtensionLength = 32;
    private const int CacheCapacity = 256;
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromHours(1);
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = CacheCapacity });
    private readonly ILogger<WindowsFileTypeIconProvider> logger = logger;

    public bool IsAvailable => true;

    public byte[]? GetPng(string extension)
    {
        if (extension.Length is 0 or > MaxExtensionLength || !extension.All(IsExtensionCharacter)) return null;

        var type = extension.ToLowerInvariant();
        return this.cache.GetOrCreate(type, entry =>
        {
            entry.Size = 1;
            entry.AbsoluteExpirationRelativeToNow = CacheLifetime;
            return this.ExtractPng(type);
        });
    }

    public void Dispose() => this.cache.Dispose();

    private static bool IsExtensionCharacter(char character)
    {
        return char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '+';
    }

    private byte[]? ExtractPng(string extension)
    {
        var filePath = Path.Combine(Path.GetTempPath(), $"mailstorage-icon-{Guid.NewGuid():N}.{extension}");
        var created = false;
        try
        {
            // The Windows API needs a file path. Its extension supplies the association without reading archived mail.
            using (File.Open(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
            }

            using var icon = Icon.ExtractAssociatedIcon(filePath);
            if (icon is null) return null;

            using var source = icon.ToBitmap();
            using var bitmap = new Bitmap(source, IconSize, IconSize);
            using var result = new MemoryStream();
            bitmap.Save(result, ImageFormat.Png);
            return result.ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or ExternalException)
        {
            this.logger.LogDebug(exception, "Windows could not supply an icon for extension {Extension}.", extension);
            return null;
        }
        finally
        {
            if (created) this.RemovePlaceholder(filePath);
        }
    }

    private void RemovePlaceholder(string filePath)
    {
        try
        {
            File.Delete(filePath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            this.logger.LogWarning(exception, "Could not remove a temporary file used to look up a Windows icon.");
        }
    }
}
