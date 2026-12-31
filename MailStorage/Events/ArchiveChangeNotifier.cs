namespace MailStorage;

internal sealed class ArchiveChangeNotifier
{
    private readonly object gate = new();
    private readonly HashSet<ArchiveChangeSubscription> subscriptions = [];

    public void NotifyMessagesChanged()
    {
        lock (this.gate)
        {
            foreach (var subscription in this.subscriptions)
            {
                subscription.NotifyMessagesChanged();
            }
        }
    }

    public ArchiveChangeSubscription Subscribe()
    {
        var subscription = new ArchiveChangeSubscription(this);
        lock (this.gate)
        {
            this.subscriptions.Add(subscription);
        }

        return subscription;
    }

    internal void Unsubscribe(ArchiveChangeSubscription subscription)
    {
        lock (this.gate)
        {
            this.subscriptions.Remove(subscription);
        }
    }
}
