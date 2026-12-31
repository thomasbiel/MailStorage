using System.Text;
using MimeKit;

namespace MailStorage;

internal static class AttachmentFileName
{
    private const int MaxNameBytes = 220;
    private const string InvalidCharacters = "<>:\"|?*";
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7",
        "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        "COM¹", "COM²", "COM³", "LPT¹", "LPT²", "LPT³"
    };

    public static string Create(string? name, int id, string mimeType)
    {
        if (name is not null)
        {
            var leaf = name[(name.LastIndexOfAny(['/', '\\']) + 1)..];
            var safe = string.Concat(leaf.Select(character => char.IsControl(character) || InvalidCharacters.Contains(character)
                ? '_'
                : character)).Trim().TrimEnd('.', ' ');

            if (safe.Length > 0)
            {
                var firstDot = safe.IndexOf('.');
                var firstComponent = firstDot < 0 ? safe : safe[..firstDot];
                if (ReservedNames.Contains(firstComponent.TrimEnd())) safe = "_" + safe;

                var limited = LimitLength(safe);
                if (limited.Length > 0) return limited;
            }
        }

        return MimeTypes.TryGetExtension(mimeType, out var extension)
            ? $"Anhang-{id}.{extension.TrimStart('.')}"
            : $"Anhang-{id}";
    }

    public static string MakeUnique(string name, HashSet<string> usedNames)
    {
        var unique = name;
        for (var index = 2; !usedNames.Add(unique); index++)
        {
            unique = $"{Path.GetFileNameWithoutExtension(name)} ({index}){Path.GetExtension(name)}";
        }

        return unique;
    }

    private static string LimitLength(string name)
    {
        if (Encoding.UTF8.GetByteCount(name) <= MaxNameBytes) return name;

        var extension = Path.GetExtension(name);
        var extensionBytes = Encoding.UTF8.GetByteCount(extension);
        var keepExtension = extensionBytes < MaxNameBytes / 2;
        var bytesRemaining = keepExtension ? MaxNameBytes - extensionBytes : MaxNameBytes;
        var source = keepExtension ? Path.GetFileNameWithoutExtension(name) : name;
        var stem = new StringBuilder();
        foreach (var rune in source.EnumerateRunes())
        {
            if (rune.Utf8SequenceLength > bytesRemaining) break;

            bytesRemaining -= rune.Utf8SequenceLength;
            stem.Append(rune);
        }

        return keepExtension ? stem.Append(extension).ToString() : stem.ToString().TrimEnd('.', ' ');
    }
}
