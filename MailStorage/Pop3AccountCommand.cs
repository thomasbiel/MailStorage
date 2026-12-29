using System.Runtime.InteropServices;
using Microsoft.Extensions.Options;

namespace MailStorage;

internal sealed class Pop3AccountCommand(
    IOptions<EmailFetcherOptions> options,
    IPop3CredentialStore credentialStore,
    Pop3Connection connection)
{
    public const string SetPassword = "--set-pop3-password";
    public const string TestConnection = "--test-pop3";
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(60);
    private readonly IOptions<EmailFetcherOptions> options = options;
    private readonly IPop3CredentialStore credentialStore = credentialStore;
    private readonly Pop3Connection connection = connection;

    public async Task<int> RunAsync(string command, TextWriter output, TextWriter errors)
    {
        try
        {
            var settings = this.options.Value;
            if (!settings.IsConfigured)
            {
                errors.WriteLine("Bitte zuerst POP3-Server und Kontoname konfigurieren.");
                return 1;
            }

            if (command == SetPassword)
            {
                return await this.SavePasswordAsync(settings.CredentialKey, output);
            }

            return await this.TestAsync(settings, output);
        }
        catch (OperationCanceledException)
        {
            errors.WriteLine("Der POP3-Test hat das Zeitlimit erreicht.");
            return 1;
        }
        catch (Exception error)
        {
            errors.WriteLine($"POP3: {error.Message}");
            return 1;
        }
    }

    private async Task<int> SavePasswordAsync(Pop3CredentialKey key, TextWriter output)
    {
        var password = OperatingSystem.IsWindows() ? WindowsCredentialPrompt.Read(key) : ReadConsolePassword(output);
        if (string.IsNullOrEmpty(password))
        {
            output.WriteLine("Passworteingabe abgebrochen.");
            return 2;
        }

        await this.credentialStore.WriteAsync(key, password, CancellationToken.None);
        output.WriteLine("POP3-Zugangsdaten im Betriebssystem-Tresor gespeichert.");
        return 0;
    }

    private async Task<int> TestAsync(EmailFetcherOptions settings, TextWriter output)
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        await using var client = await this.connection.OpenAsync(settings, timeout.Token);
        var count = client.Count;
        if (count > 0)
        {
            await using var message = await client.GetStreamAsync(count - 1, cancellationToken: timeout.Token);
            var sample = new byte[1];
            if (await message.ReadAsync(sample, timeout.Token) == 0)
            {
                throw new IOException("Der POP3-Server hat eine leere Testnachricht geliefert.");
            }
        }

        await client.DisconnectAsync(quit: true, timeout.Token);
        output.WriteLine(count > 0
            ? $"POP3-Anmeldung erfolgreich. {count} Nachrichten im Postfach, eine Nachricht testweise gelesen."
            : "POP3-Anmeldung erfolgreich. Das Postfach ist leer.");

        return 0;
    }

    private static string? ReadConsolePassword(TextWriter output)
    {
        if (Console.IsInputRedirected)
        {
            throw new InvalidOperationException("Bitte die Passworteingabe in einem interaktiven Terminal starten.");
        }

        output.Write("Mail- oder App-Passwort (Eingabe ausgeblendet): ");
        var password = new List<char>();
        try
        {
            while (true)
            {
                var input = Console.ReadKey(intercept: true);
                switch (input.Key)
                {
                    case ConsoleKey.Enter:
                        return new string(CollectionsMarshal.AsSpan(password));
                    case ConsoleKey.Escape:
                        return null;
                    case ConsoleKey.Backspace when password.Count > 0:
                        password[^1] = '\0';
                        password.RemoveAt(password.Count - 1);
                        break;
                    default:
                        if (!char.IsControl(input.KeyChar))
                        {
                            password.Add(input.KeyChar);
                        }

                        break;
                }
            }
        }
        finally
        {
            CollectionsMarshal.AsSpan(password).Clear();
            output.WriteLine();
        }
    }
}
