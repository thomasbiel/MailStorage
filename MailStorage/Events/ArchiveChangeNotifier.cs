using System.Threading.Channels;

namespace MailStorage;

internal sealed class ArchiveChangeNotifier
{
    private readonly object gate = new();
    private readonly HashSet<Channel<bool>> subscribers = [];

    public void NotifyMessagesChanged()
    {
        lock (this.gate)
        {
            foreach (var subscriber in this.subscribers)
            {
                subscriber.Writer.TryWrite(true);
            }
        }
    }

    public ChannelReader<bool> Subscribe(out Action dispose)
    {
        var channel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });
        lock (this.gate)
        {
            this.subscribers.Add(channel);
        }

        dispose = () =>
        {
            lock (this.gate)
            {
                this.subscribers.Remove(channel);
            }

            channel.Writer.TryComplete();
        };
        return channel.Reader;
    }
}
