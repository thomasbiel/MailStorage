namespace MailStorage;

internal interface IFileTypeIconProvider
{
    bool IsAvailable { get; }
    byte[]? GetPng(string extension);
}
