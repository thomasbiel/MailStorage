namespace MailStorage;

internal static class ArchiveEventStream
{
    private const string ContentType = "text/event-stream";
    private const string RetryDirective = "retry: 5000\n\n";
    private const string MessagesChangedEvent = "event: messages-changed\ndata: {}\n\n";
    private const string KeepAliveComment = ": ping\n\n";
    private static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(15);

    public static async Task StreamAsync(
        HttpContext context,
        ArchiveChangeNotifier notifier,
        IHostApplicationLifetime lifetime,
        CancellationToken cancellationToken)
    {
        ConfigureResponse(context.Response);
        using var subscription = notifier.Subscribe();
        using var streamCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            lifetime.ApplicationStopping);
        var streamToken = streamCancellation.Token;
        try
        {
            await WriteAsync(context.Response, RetryDirective, streamToken);
            while (!streamToken.IsCancellationRequested)
            {
                if (await WaitForMessagesChangedAsync(subscription, streamToken))
                {
                    await WriteAsync(context.Response, MessagesChangedEvent, streamToken);
                }
                else
                {
                    await WriteAsync(context.Response, KeepAliveComment, streamToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException)
        {
        }
    }

    private static void ConfigureResponse(HttpResponse response)
    {
        response.ContentType = ContentType;
        response.Headers.CacheControl = "no-cache";
        response.Headers["X-Accel-Buffering"] = "no";
    }

    private static async Task<bool> WaitForMessagesChangedAsync(
        ArchiveChangeSubscription subscription,
        CancellationToken cancellationToken)
    {
        using var keepAlive = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        keepAlive.CancelAfter(KeepAliveInterval);
        try
        {
            await subscription.WaitForMessagesChangedAsync(keepAlive.Token);
            return true;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private static async Task WriteAsync(HttpResponse response, string payload, CancellationToken cancellationToken)
    {
        await response.WriteAsync(payload, cancellationToken);
        await response.Body.FlushAsync(cancellationToken);
    }
}
