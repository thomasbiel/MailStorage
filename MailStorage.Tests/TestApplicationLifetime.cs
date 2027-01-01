using Microsoft.Extensions.Hosting;

namespace MailStorage.Tests;

internal sealed class TestApplicationLifetime : IHostApplicationLifetime
{
    private readonly CancellationTokenSource stopping = new();

    public CancellationToken ApplicationStarted => CancellationToken.None;

    public CancellationToken ApplicationStopping => this.stopping.Token;

    public CancellationToken ApplicationStopped => CancellationToken.None;

    public void StopApplication()
    {
        this.stopping.Cancel();
    }
}
