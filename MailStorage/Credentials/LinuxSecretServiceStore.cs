using System.ComponentModel;
using System.Diagnostics;

namespace MailStorage;

internal sealed class LinuxSecretServiceStore : IPop3CredentialStore
{
    public Task<string?> ReadAsync(Pop3CredentialKey key, CancellationToken cancellationToken)
    {
        return RunAsync(key, null, cancellationToken);
    }

    public async Task WriteAsync(Pop3CredentialKey key, string password, CancellationToken cancellationToken)
    {
        await RunAsync(key, password, cancellationToken);
    }

    private static async Task<string?> RunAsync(
        Pop3CredentialKey key,
        string? password,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo
        {
            FileName = "secret-tool",
            UseShellExecute = false,
            RedirectStandardInput = password is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        start.ArgumentList.Add(password is null ? "lookup" : "store");
        if (password is not null)
        {
            start.ArgumentList.Add($"--label=MailStorage POP3 ({key.UserName})");
        }

        start.ArgumentList.Add("service");
        start.ArgumentList.Add(key.Service);
        start.ArgumentList.Add("account");
        start.ArgumentList.Add(key.UserName);

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception error)
        {
            throw new InvalidOperationException("The Linux Secret Service client secret-tool could not be started.", error);
        }

        try
        {
            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
            if (password is not null)
            {
                await process.StandardInput.WriteAsync(password.AsMemory(), cancellationToken);
                process.StandardInput.Close();
            }

            await process.WaitForExitAsync(cancellationToken);
            var output = await outputTask;
            var diagnostic = await errorTask;
            if (process.ExitCode == 0)
            {
                return password is null ? output.TrimEnd('\r', '\n') : null;
            }

            if (password is null && process.ExitCode == 1 && string.IsNullOrWhiteSpace(diagnostic))
            {
                return null;
            }

            throw new InvalidOperationException(
                "The Linux Secret Service could not access the credential. Check the keyring is unlocked.");
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
    }
}
