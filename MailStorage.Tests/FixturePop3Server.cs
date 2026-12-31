using System.Globalization;
using System.Net.Sockets;
using System.Text;

namespace MailStorage.Tests;

internal sealed class FixturePop3Server(
    TcpListener listener,
    IReadOnlyList<string> messages,
    bool supportsUids,
    bool supportsTop = false,
    int? rejectedDelete = null)
{
    private readonly TcpListener listener = listener;
    private readonly IReadOnlyList<string> messages = messages;
    private readonly bool supportsUids = supportsUids;
    private readonly bool supportsTop = supportsTop;
    private readonly int? rejectedDelete = rejectedDelete;

    public async Task<IReadOnlyList<string>> ServeAsync(CancellationToken cancellationToken)
    {
        using var peer = await this.listener.AcceptTcpClientAsync(cancellationToken);
        await using var stream = peer.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        await using var writer = new StreamWriter(stream, Encoding.ASCII, leaveOpen: true)
        {
            AutoFlush = true,
            NewLine = "\r\n"
        };

        await writer.WriteLineAsync("+OK Local POP3 mailbox");
        var commands = new List<string>();
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            var parts = line.Split(' ');
            var verb = parts[0];
            var number = parts.Length > 1 && int.TryParse(parts[1], out var parsed) ? parsed : 0;
            if (verb is "TOP" or "RETR" or "DELE" or "QUIT") commands.Add(line);

            var response = verb switch
            {
                "CAPA" => this.Capabilities(),
                "USER" or "PASS" or "QUIT" => "+OK",
                "STAT" => $"+OK {this.messages.Count} 1024",
                "UIDL" when this.supportsUids => this.Uids(number),
                "TOP" when this.supportsTop => "+OK\r\n" + ReadHeaders(this.messages[number - 1]) + "\r\n.",
                "RETR" => "+OK\r\n" + this.messages[number - 1].TrimEnd('\r', '\n') + "\r\n.",
                "DELE" when number == this.rejectedDelete => "-ERR Deletion rejected for fixture",
                "DELE" => "+OK",
                _ => "-ERR Unexpected command"
            };

            await writer.WriteLineAsync(response);
            if (verb == "QUIT") break;
        }

        return commands;
    }

    private string Capabilities()
    {
        return "+OK\r\nUSER\r\n" + (this.supportsUids ? "UIDL\r\n" : string.Empty)
            + (this.supportsTop ? "TOP\r\n" : string.Empty) + ".";
    }

    private string Uids(int number)
    {
        if (number > 0) return $"+OK {number} fixture-{number}";

        var entries = Enumerable.Range(1, this.messages.Count)
            .Select(index => $"{index.ToString(CultureInfo.InvariantCulture)} fixture-{index}\r\n");

        return "+OK\r\n" + string.Concat(entries) + ".";
    }

    private static string ReadHeaders(string message)
    {
        const string separator = "\r\n\r\n";
        var end = message.IndexOf(separator, StringComparison.Ordinal);
        return end < 0 ? message : message[..(end + separator.Length)];
    }
}
