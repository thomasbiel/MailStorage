using System.Threading.Channels;

namespace MailStorage;

internal sealed class ArchiveChangeSubscription : IDisposable
{
    private const int SignalCapacity = 1;
    private readonly ArchiveChangeNotifier notifier;
    private readonly Channel<bool> changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(SignalCapacity)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
        SingleWriter = false
    });
    private int disposed;

    internal ArchiveChangeSubscription(ArchiveChangeNotifier notifier)
    {
        this.notifier = notifier;
    }

    public async Task WaitForMessagesChangedAsync(CancellationToken cancellationToken)
    {
        if (!await this.changes.Reader.WaitToReadAsync(cancellationToken))
        {
            throw new ObjectDisposedException(nameof(ArchiveChangeSubscription));
        }

        while (this.changes.Reader.TryRead(out _))
        {
        }
    }

    internal void NotifyMessagesChanged()
    {
        this.changes.Writer.TryWrite(true);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref this.disposed, 1) != 0)
        {
            return;
        }

        this.notifier.Unsubscribe(this);
        this.changes.Writer.TryComplete();
    }
}
