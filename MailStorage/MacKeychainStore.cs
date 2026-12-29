using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace MailStorage;

internal sealed class MacKeychainStore : IPop3CredentialStore
{
    private const string SecurityFramework = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const int NotFound = -25300;
    private const int DuplicateItem = -25299;

    public Task<string?> ReadAsync(Pop3CredentialKey key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var service = Encoding.UTF8.GetBytes(key.Service);
        var account = Encoding.UTF8.GetBytes(key.UserName);
        var status = FindPassword(
            IntPtr.Zero,
            (uint)service.Length,
            service,
            (uint)account.Length,
            account,
            out var length,
            out var data,
            IntPtr.Zero);

        if (status == NotFound) return Task.FromResult<string?>(null);

        ThrowOnError(status);
        try
        {
            return Task.FromResult<string?>(Marshal.PtrToStringUTF8(data, checked((int)length)));
        }
        finally
        {
            SecKeychainItemFreeContent(IntPtr.Zero, data);
        }
    }

    public Task WriteAsync(Pop3CredentialKey key, string password, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var service = Encoding.UTF8.GetBytes(key.Service);
        var account = Encoding.UTF8.GetBytes(key.UserName);
        var secret = Encoding.UTF8.GetBytes(password);
        try
        {
            var status = SecKeychainAddGenericPassword(
                IntPtr.Zero,
                (uint)service.Length,
                service,
                (uint)account.Length,
                account,
                (uint)secret.Length,
                secret,
                IntPtr.Zero);

            if (status == DuplicateItem)
            {
                UpdateExisting(service, account, secret);
            }
            else
            {
                ThrowOnError(status);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }

        return Task.CompletedTask;
    }

    private static void UpdateExisting(byte[] service, byte[] account, byte[] secret)
    {
        ThrowOnError(FindItem(
            IntPtr.Zero,
            (uint)service.Length,
            service,
            (uint)account.Length,
            account,
            IntPtr.Zero,
            IntPtr.Zero,
            out var item));

        try
        {
            ThrowOnError(SecKeychainItemModifyAttributesAndData(item, IntPtr.Zero, (uint)secret.Length, secret));
        }
        finally
        {
            CFRelease(item);
        }
    }

    private static void ThrowOnError(int status)
    {
        if (status != 0)
        {
            throw new InvalidOperationException($"macOS Keychain returned error {status}.");
        }
    }

    [DllImport(SecurityFramework, EntryPoint = "SecKeychainFindGenericPassword")]
    private static extern int FindPassword(
        IntPtr keychain, uint serviceLength, byte[] service, uint accountLength, byte[] account,
        out uint passwordLength, out IntPtr password, IntPtr item);

    [DllImport(SecurityFramework, EntryPoint = "SecKeychainFindGenericPassword")]
    private static extern int FindItem(
        IntPtr keychain, uint serviceLength, byte[] service, uint accountLength, byte[] account,
        IntPtr passwordLength, IntPtr password, out IntPtr item);

    [DllImport(SecurityFramework)]
    private static extern int SecKeychainAddGenericPassword(
        IntPtr keychain, uint serviceLength, byte[] service, uint accountLength, byte[] account,
        uint passwordLength, byte[] password, IntPtr item);

    [DllImport(SecurityFramework)]
    private static extern int SecKeychainItemModifyAttributesAndData(
        IntPtr item, IntPtr attributes, uint passwordLength, byte[] password);

    [DllImport(SecurityFramework)]
    private static extern int SecKeychainItemFreeContent(IntPtr attributes, IntPtr data);

    [DllImport(CoreFoundation)]
    private static extern void CFRelease(IntPtr item);
}
