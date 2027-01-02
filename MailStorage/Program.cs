using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using MailKit.Security;
using MailStorage;
using Microsoft.Extensions.Logging.EventLog;
using Microsoft.Extensions.Options;

var isImport = args.Length > 0 && args[0] == ArchiveImportCommand.CommandName;
var command = args.FirstOrDefault();
var isPop3Command = command is Pop3AccountCommand.SetPassword or Pop3AccountCommand.TestConnection;
var configurationArgs = isImport ? [] : isPop3Command ? args[1..] : args;
var builder = WebApplication.CreateBuilder(configurationArgs);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true)
    .AddEnvironmentVariables()
    .AddCommandLine(configurationArgs);
builder.Services.AddWindowsService(options => options.ServiceName = builder.Environment.ApplicationName);
if (OperatingSystem.IsWindows())
{
    builder.Logging.AddFilter<EventLogLoggerProvider>(null, LogLevel.None);
}

if (!isImport && !isPop3Command)
{
    builder.Services.AddSingleton<ILoggerProvider>(services =>
    {
        var directory = ResolveStorageDirectory(services);
        Directory.CreateDirectory(directory);
        return new FileLoggerProvider(Path.Combine(directory, FileLoggerProvider.DefaultLogFileName));
    });
}

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(
        new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false)));
builder.Services.AddOptions<EmailFetcherOptions>()
    .BindConfiguration(EmailFetcherOptions.SectionName);
builder.Services.AddOptions<ArchiveStorageOptions>()
    .Bind(builder.Configuration)
    .Validate(options => !string.IsNullOrWhiteSpace(options.StoragePath), "StoragePath is required.")
    .ValidateOnStart();

builder.Services.AddOptions<EmailSenderOptions>()
    .BindConfiguration(EmailSenderOptions.SectionName)
    .Validate(options => options.Port is > IPEndPoint.MinPort and <= IPEndPoint.MaxPort,
        "EmailSender:Port must be a valid TCP port.")
    .Validate(options => options.SocketOptions is SecureSocketOptions.StartTls or SecureSocketOptions.SslOnConnect,
        "EmailSender requires TLS.")
    .ValidateOnStart();

builder.Services.AddSingleton<ArchiveChangeNotifier>();
builder.Services.AddHostedService<EmailFetcher>();
builder.Services.AddHostedService<ArchiveAttachmentIndexer>();
builder.Services.AddHostedService<ArchiveRetentionWorker>();
builder.Services.AddHostedService<Pop3ServerRetentionWorker>();
builder.Services.AddSingleton<IPop3CredentialStore>(_ => OperatingSystem.IsWindows()
    ? new WindowsCredentialStore()
    : OperatingSystem.IsMacOS() ? new MacKeychainStore()
    : OperatingSystem.IsLinux() ? new LinuxSecretServiceStore()
    : throw new PlatformNotSupportedException("No operating-system credential store is available."));

builder.Services.AddSingleton<Pop3Connection>();
builder.Services.AddSingleton(services => new EmailSender(
    services.GetRequiredService<ArchiveAccountStore>(),
    services.GetRequiredService<IPop3CredentialStore>()));
builder.Services.AddSingleton<Pop3AccountCommand>();
builder.Services.AddSingleton(services =>
{
    var directory = ResolveStorageDirectory(services);
    Directory.CreateDirectory(directory);
    return new ArchiveDatabase(Path.Combine(directory, "mailstorage.sqlite"));
});

builder.Services.AddSingleton<ArchiveQueries>();
builder.Services.AddSingleton<IFileTypeIconProvider>(services => OperatingSystem.IsWindows()
    ? new WindowsFileTypeIconProvider(services.GetRequiredService<ILogger<WindowsFileTypeIconProvider>>())
    : new UnavailableFileTypeIconProvider());
builder.Services.AddSingleton(services => new SentMessageArchive(
    services.GetRequiredService<ArchiveDatabase>(),
    services.GetRequiredService<ArchiveAccountStore>(),
    services.GetRequiredService<ArchiveChangeNotifier>()));
builder.Services.AddSingleton<ArchiveAccountStore>();
builder.Services.AddSingleton<ArchiveAccountTester>();
builder.Services.AddSingleton<ArchiveFolderStore>();
builder.Services.AddSingleton<ArchiveRuleStore>();
builder.Services.AddSingleton<ArchiveImportCommand>();

await using var app = builder.Build();
if (isImport)
{
    var import = app.Services.GetRequiredService<ArchiveImportCommand>();
    return import.Run(args.AsSpan(1), Console.Out, Console.Error);
}

if (isPop3Command)
{
    var pop3 = app.Services.GetRequiredService<Pop3AccountCommand>();
    return await pop3.RunAsync(command!, Console.Out, Console.Error);
}

app.Use(async (context, next) =>
{
    if (context.Connection.RemoteIpAddress is not { } address || !IPAddress.IsLoopback(address))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }

    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data:; font-src 'self' data:; connect-src 'self'; frame-src 'self'; " +
        "object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.Headers.CacheControl = "no-store";
    }

    await next(context);
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.MapArchiveEndpoints();
await app.RunAsync();
return 0;

static string ResolveStorageDirectory(IServiceProvider services)
{
    var settings = services.GetRequiredService<IOptions<ArchiveStorageOptions>>().Value;
    var environment = services.GetRequiredService<IHostEnvironment>();
    return settings.ResolveStoragePath(environment.ContentRootPath);
}
