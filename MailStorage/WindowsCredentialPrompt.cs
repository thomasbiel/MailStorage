using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace MailStorage;

internal static class WindowsCredentialPrompt
{
    private const int UserNameBufferSize = 514;
    private const int PasswordBufferSize = 257;
    private const uint AlwaysShowUi = 0x80;
    private const uint DoNotPersist = 0x2;
    private const uint GenericCredentials = 0x40000;
    private const uint KeepUserName = 0x100000;
    private const int Cancelled = 1223;

    public static string? Read(Pop3CredentialKey key)
    {
        var dialog = new DialogInfo
        {
            Size = Marshal.SizeOf<DialogInfo>(),
            Caption = "MailStorage – POP3-Zugang",
            Message = $"Gib das Mail- oder App-Passwort für {key.UserName} ein. Es wird im Windows-Tresor gespeichert."
        };

        var userName = new StringBuilder(key.UserName, UserNameBufferSize);
        var password = Marshal.AllocCoTaskMem(PasswordBufferSize * sizeof(char));
        var save = false;
        try
        {
            ClearPasswordBuffer(password);
            var result = Prompt(
                ref dialog,
                key.Target,
                IntPtr.Zero,
                0,
                userName,
                UserNameBufferSize,
                password,
                PasswordBufferSize,
                ref save,
                AlwaysShowUi | DoNotPersist | GenericCredentials | KeepUserName);

            return result switch
            {
                0 => Marshal.PtrToStringUni(password),
                Cancelled => null,
                _ => throw new Win32Exception(result, "The Windows credential dialog could not be completed.")
            };
        }
        finally
        {
            ClearPasswordBuffer(password);
            Marshal.FreeCoTaskMem(password);
        }
    }

    private static void ClearPasswordBuffer(IntPtr password)
    {
        for (var index = 0; index < PasswordBufferSize; index++)
        {
            Marshal.WriteInt16(password, index * sizeof(char), 0);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DialogInfo
    {
        public int Size;
        public IntPtr Parent;
        public string Message;
        public string Caption;
        public IntPtr Banner;
    }

    [DllImport("credui.dll", EntryPoint = "CredUIPromptForCredentialsW", CharSet = CharSet.Unicode)]
    private static extern int Prompt(
        ref DialogInfo dialog,
        string target,
        IntPtr reserved,
        int authError,
        StringBuilder userName,
        int userNameSize,
        IntPtr password,
        int passwordSize,
        [MarshalAs(UnmanagedType.Bool)] ref bool save,
        uint flags);
}
