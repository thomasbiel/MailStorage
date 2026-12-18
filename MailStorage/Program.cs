using System.Net;
using MailKit.Security;
using MailStorage;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddWindowsService(options => options.ServiceName = builder.Environment.ApplicationName);
builder.Services.AddOptions<EmailFetcherOptions>()
    .BindConfiguration(EmailFetcherOptions.SectionName)
    .Validate(
        options => string.IsNullOrWhiteSpace(options.Host) ||
            (!string.IsNullOrWhiteSpace(options.UserName) && !string.IsNullOrEmpty(options.Password)),
        "EmailFetcher requires UserName and Password when Host is configured.")
    .Validate(options => options.Port is > IPEndPoint.MinPort and <= IPEndPoint.MaxPort,
        "EmailFetcher:Port must be a valid TCP port.")
    .Validate(
        options => options.SocketOptions is SecureSocketOptions.SslOnConnect or SecureSocketOptions.StartTls
            or SecureSocketOptions.None,
        "EmailFetcher:SocketOptions must be SslOnConnect, StartTls or None.")
    .Validate(
        options => options.PollInterval >= TimeSpan.FromMilliseconds(1) &&
            options.PollInterval <= TimeSpan.FromMilliseconds(uint.MaxValue - 1),
        "EmailFetcher:PollInterval must be a positive interval supported by Task.Delay.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.StoragePath), "EmailFetcher:StoragePath is required.")
    .ValidateOnStart();

builder.Services.AddHostedService<EmailFetcher>();

var app = builder.Build();
app.MapGet("/", () => "MailStorage");
app.Run();
