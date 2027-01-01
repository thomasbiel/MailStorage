using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class ArchiveEventStreamTests
{
    [Test]
    public async Task Stops_Streaming_When_Application_Begins_Shutdown()
    {
        var notifier = new ArchiveChangeNotifier();
        var lifetime = new TestApplicationLifetime();
        var context = new DefaultHttpContext();
        using var body = new MemoryStream();
        context.Response.Body = body;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var stream = ArchiveEventStream.StreamAsync(
            context,
            notifier,
            lifetime,
            CancellationToken.None);
        while (body.Length == 0)
        {
            await Task.Delay(10, timeout.Token);
        }

        lifetime.StopApplication();
        await stream.WaitAsync(timeout.Token);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.Response.ContentType, Is.EqualTo("text/event-stream"));
            Assert.That(stream.IsCompletedSuccessfully, Is.True);
        }
    }

    [Test]
    public async Task Active_Event_Stream_Does_Not_Delay_Host_Shutdown()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        await using var app = builder.Build();
        var notifier = new ArchiveChangeNotifier();
        app.Run(context => context.Request.Path == "/events"
            ? ArchiveEventStream.StreamAsync(
                context,
                notifier,
                context.RequestServices.GetRequiredService<IHostApplicationLifetime>(),
                context.RequestAborted)
            : Task.CompletedTask);
        await app.StartAsync();

        var address = app.Urls.Single();
        using var client = new HttpClient();
        using var response = await client.GetAsync($"{address}/events", HttpCompletionOption.ResponseHeadersRead);
        var stopwatch = Stopwatch.StartNew();
        await app.StopAsync().WaitAsync(TimeSpan.FromSeconds(3));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.IsSuccessStatusCode, Is.True);
            Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)));
        }
    }
}
