using System.Buffers;

namespace MailStorage;

internal static class MboxReader
{
    private const int BufferSize = 64 * 1024;
    private const byte LineFeed = (byte)'\n';
    private const byte Quote = (byte)'>';
    private static ReadOnlySpan<byte> EnvelopePrefix => "From "u8;

    public static IEnumerable<byte[]> ReadMessages(Stream source, CancellationToken cancellationToken)
    {
        using var message = new MemoryStream();
        var hasEnvelope = false;
        var separatorLength = 0;
        foreach (var line in ReadLines(source, cancellationToken))
        {
            if (line.Span.StartsWith(EnvelopePrefix))
            {
                if (hasEnvelope)
                {
                    yield return FinishMessage(message, separatorLength);
                }

                hasEnvelope = true;
                separatorLength = 0;
                continue;
            }

            if (!hasEnvelope)
            {
                throw new FormatException("The first line of the Mbox file must be a From separator.");
            }

            separatorLength = line.Span.SequenceEqual("\n"u8) || line.Span.SequenceEqual("\r\n"u8)
                ? line.Length
                : 0;

            message.Write(UnquoteFromLine(line.Span));
        }

        if (hasEnvelope)
        {
            yield return FinishMessage(message, separatorLength);
        }
    }

    private static byte[] FinishMessage(MemoryStream message, int separatorLength)
    {
        // Thunderbird appends one empty line after the MIME message.
        message.SetLength(message.Length - separatorLength);
        var mime = message.ToArray();
        message.SetLength(0);
        return mime;
    }

    private static ReadOnlySpan<byte> UnquoteFromLine(ReadOnlySpan<byte> line)
    {
        var offset = 0;
        while (offset < line.Length && line[offset] == Quote)
        {
            offset++;
        }

        return offset > 0 && line[offset..].StartsWith(EnvelopePrefix) ? line[1..] : line;
    }

    private static IEnumerable<ReadOnlyMemory<byte>> ReadLines(Stream source, CancellationToken cancellationToken)
    {
        var buffer = new byte[BufferSize];
        var pending = new ArrayBufferWriter<byte>();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bytesRead = source.Read(buffer);
            if (bytesRead == 0) break;

            var start = 0;
            while (start < bytesRead)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var newline = Array.IndexOf(buffer, LineFeed, start, bytesRead - start);
                if (newline < 0)
                {
                    pending.Write(buffer.AsSpan(start, bytesRead - start));
                    break;
                }

                var length = newline - start + 1;
                if (pending.WrittenCount == 0)
                {
                    yield return buffer.AsMemory(start, length);
                }
                else
                {
                    pending.Write(buffer.AsSpan(start, length));
                    yield return pending.WrittenMemory;
                    pending.Clear();
                }

                start = newline + 1;
            }
        }

        if (pending.WrittenCount > 0)
        {
            yield return pending.WrittenMemory;
        }
    }
}
