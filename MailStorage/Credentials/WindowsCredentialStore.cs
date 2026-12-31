using System.ComponentModel;
using System.Runtime.InteropServices;

namespace MailStorage;

internal sealed class WindowsCredentialStore : IPop3CredentialStore
{
    private const uint Generic = 1;
    private const uint PersistOnMachine = 2;
    private const int NotFound = 1168;

    public Task<string?> ReadAsync(Pop3CredentialKey key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CredRead(key.Target, Generic, 0, out var address))
        {
            var error = Marshal.GetLastWin32Error();
            return error == NotFound
                ? Task.FromResult<string?>(null)
                : throw new Win32Exception(error, "Windows Credential Manager could not read the POP3 credential.");
        }

        try
        {
            var credential = Marshal.PtrToStructure<NativeCredential>(address);
            if (credential.BlobSize == 0 || credential.Blob == IntPtr.Zero)
            {
                return Task.FromResult<string?>(null);
            }

            if (credential.BlobSize % sizeof(char) != 0)
            {
                throw new InvalidOperationException("The saved Windows credential has an invalid password encoding.");
            }

            var password = Marshal.PtrToStringUni(credential.Blob, checked((int)credential.BlobSize / sizeof(char)));
            return Task.FromResult<string?>(password?.TrimEnd('\0'));
        }
        finally
        {
            CredFree(address);
        }
    }

    public Task WriteAsync(Pop3CredentialKey key, string password, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var buffer = Marshal.StringToCoTaskMemUni(password);
        try
        {
            var credential = new NativeCredential
            {
                Type = Generic,
                TargetName = key.Target,
                BlobSize = checked((uint)password.Length * sizeof(char)),
                Blob = buffer,
                Persist = PersistOnMachine,
                UserName = key.UserName
            };

            if (!CredWrite(ref credential, 0))
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(), "Windows Credential Manager could not save the POP3 credential.");
            }
        }
        finally
        {
            Marshal.ZeroFreeCoTaskMemUnicode(buffer);
        }

        return Task.CompletedTask;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint BlobSize;
        public IntPtr Blob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref NativeCredential credential, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr credential);
}
