namespace MailStorage;

internal sealed class UnavailableFileTypeIconProvider : IFileTypeIconProvider
{
    public bool IsAvailable => false;

    public byte[]? GetPng(string extension) => null;
}
