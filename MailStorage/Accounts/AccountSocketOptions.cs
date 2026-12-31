using MailKit.Security;

namespace MailStorage;

internal static class AccountSocketOptions
{
    public const string DefaultPop3 = "SslOnConnect";
    public const string DefaultSmtp = "StartTls";

    public static bool IsSupported(string? value)
    {
        return value is "SslOnConnect" or "StartTls" or "None";
    }

    public static SecureSocketOptions Parse(string value)
    {
        return value switch
        {
            "SslOnConnect" => SecureSocketOptions.SslOnConnect,
            "StartTls" => SecureSocketOptions.StartTls,
            "None" => SecureSocketOptions.None,
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unsupported socket options.")
        };
    }

    public static string From(SecureSocketOptions value)
    {
        return value switch
        {
            SecureSocketOptions.SslOnConnect => "SslOnConnect",
            SecureSocketOptions.StartTls => "StartTls",
            SecureSocketOptions.None => "None",
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unsupported socket options.")
        };
    }
}
