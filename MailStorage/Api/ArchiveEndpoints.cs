namespace MailStorage;

internal static class ArchiveEndpoints
{
    private const int MaxSearchLength = 500;

    public static void MapArchiveEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/events", StreamEvents);
        api.MapGet("/folders", (ArchiveQueries archive) => archive.GetFolders());
        api.MapPost("/folders", CreateFolder);
        api.MapPut("/folders/order", SaveFolderOrder);
        api.MapPut("/folders/{id:long}", RenameFolder);
        api.MapPut("/folders/{id:long}/retention", SaveFolderRetention);
        api.MapPost("/folders/{id:long}/dissolve", DissolveFolder);
        api.MapDelete("/folders/{id:long}", (long id, ArchiveFolderStore folders) =>
            folders.Delete(id) ? Results.NoContent() : Results.NotFound());

        api.MapGet("/accounts", (ArchiveQueries archive) => archive.GetAccounts());
        api.MapPost("/accounts", CreateAccount);
        api.MapPut("/accounts/{id:long}", UpdateAccount);
        api.MapPost("/accounts/{id:long}/test", TestAccount);
        api.MapDelete("/accounts/{id:long}", (long id, ArchiveAccountStore accounts) =>
            accounts.Delete(id) ? Results.NoContent() : Results.NotFound());
        api.MapGet("/rules", (ArchiveRuleStore rules) => rules.GetAll());
        api.MapPost("/rules", CreateRule);
        api.MapPut("/rules/{id:long}", UpdateRule);
        api.MapPost("/rules/{id:long}/execute", ExecuteRule);
        api.MapDelete("/rules/{id:long}", (long id, ArchiveRuleStore rules) =>
            rules.Delete(id) ? Results.NoContent() : Results.NotFound());

        api.MapGet("/messages", ListMessages);
        api.MapGet("/messages/{id:long}/rule-source", (long id, ArchiveQueries archive) =>
            archive.GetRuleSource(id) is { } source ? Results.Ok(source) : Results.NotFound());
        api.MapGet("/messages/{id:long}", (long id, ArchiveQueries archive, IFileTypeIconProvider icons) =>
            archive.GetMessage(id) is { } message
                ? Results.Ok(message with { FileTypeIconsAvailable = icons.IsAvailable })
                : Results.NotFound());

        api.MapGet("/file-type-icons/{extension}", (string extension, IFileTypeIconProvider icons) =>
            icons.GetPng(extension) is { } png ? Results.File(png, "image/png") : Results.NotFound());

        api.MapGet("/messages/{id:long}/eml", (long id, ArchiveQueries archive) =>
            archive.GetOriginal(id) is { } mime
                ? Results.File(mime, "message/rfc822", $"message-{id}.eml")
                : Results.NotFound());

        api.MapArchiveAttachments();
        api.MapArchiveCompose();

        api.MapPut("/messages/folder", MoveMessages);
        api.MapPut("/messages/read", UpdateMessageReadStatus);
        api.MapPut("/messages/{id:long}/folder", (long id, FolderAssignment assignment, ArchiveQueries archive) =>
            assignment.FolderId > 0 && archive.MoveToFolder(id, assignment.FolderId)
                ? Results.NoContent()
                : Results.NotFound());

        api.MapPut("/messages/{id:long}/read", (long id, ArchiveQueries archive) =>
            archive.MarkRead(id) ? Results.NoContent() : Results.NotFound());
        api.MapDelete("/messages/{id:long}/read", (long id, ArchiveQueries archive) =>
            archive.MarkUnread(id) ? Results.NoContent() : Results.NotFound());

        api.MapPut("/messages/{id:long}/trash", (long id, ArchiveQueries archive) =>
            archive.MoveToTrash(id) ? Results.NoContent() : Results.NotFound());
    }

    private static async Task StreamEvents(
        HttpContext context,
        ArchiveChangeNotifier notifier,
        CancellationToken cancellationToken)
    {
        context.Response.ContentType = "text/event-stream";
        context.Response.Headers.CacheControl = "no-cache";
        context.Response.Headers["X-Accel-Buffering"] = "no";
        await context.Response.WriteAsync("retry: 5000\n\n", cancellationToken);
        await context.Response.Body.FlushAsync(cancellationToken);
        var reader = notifier.Subscribe(out var dispose);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                wait.CancelAfter(TimeSpan.FromSeconds(15));
                try
                {
                    if (await reader.WaitToReadAsync(wait.Token))
                    {
                        while (reader.TryRead(out _))
                        {
                        }

                        await context.Response.WriteAsync("event: messages-changed\ndata: {}\n\n", cancellationToken);
                        await context.Response.Body.FlushAsync(cancellationToken);
                    }
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    await context.Response.WriteAsync(": ping\n\n", cancellationToken);
                    await context.Response.Body.FlushAsync(cancellationToken);
                }
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException)
        {
        }
        finally
        {
            dispose();
        }
    }

    private static IResult MoveMessages(MessageFolderMove move, ArchiveQueries archive)
    {
        if (move.FolderId <= 0 || !AreValidMessageIds(move.MessageIds)) return Results.BadRequest();

        return archive.MoveToFolder(move.MessageIds, move.FolderId) ? Results.NoContent() : Results.NotFound();
    }

    private static IResult UpdateMessageReadStatus(MessageReadUpdate update, ArchiveQueries archive)
    {
        if (!AreValidMessageIds(update.MessageIds)) return Results.BadRequest();

        return archive.SetRead(update.MessageIds, update.IsRead) ? Results.NoContent() : Results.NotFound();
    }

    private static bool AreValidMessageIds([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] IReadOnlyList<long>? ids)
    {
        return ids is { Count: > 0 and <= ArchiveQueries.MaxPageSize } && ids.All(id => id > 0);
    }

    private static IResult CreateFolder(ArchiveFolderName input, ArchiveFolderStore folders)
    {
        var name = input.GetValidName();
        if (name is null) return Results.BadRequest();

        return folders.Create(name) is { } id
            ? Results.Created($"/api/folders/{id}", new ArchiveFolder(
                id,
                name,
                Count: 0,
                UnreadCount: 0))
            : Results.Conflict();
    }

    private static IResult RenameFolder(long id, ArchiveFolderName input, ArchiveFolderStore folders)
    {
        var name = input.GetValidName();
        if (name is null) return Results.BadRequest();

        return folders.Rename(id, name) switch
        {
            ArchiveFolderUpdate.Updated => Results.NoContent(),
            ArchiveFolderUpdate.NotFound => Results.NotFound(),
            _ => Results.Conflict()
        };
    }

    private static IResult SaveFolderRetention(
        long id,
        ArchiveFolderRetention input,
        ArchiveFolderStore folders)
    {
        if (!input.IsValid()) return Results.BadRequest();

        return folders.SaveRetention(id, input.RetentionDays) ? Results.NoContent() : Results.NotFound();
    }

    private static IResult SaveFolderOrder(ArchiveFolderOrder order, ArchiveFolderStore folders)
    {
        if (order.Ids is null) return Results.BadRequest();

        return folders.SaveOrder(order.Ids) ? Results.NoContent() : Results.Conflict();
    }

    private static IResult DissolveFolder(long id, ArchiveFolderTarget target, ArchiveFolderStore folders)
    {
        if (target.TargetId is not > 0 || target.TargetId == id) return Results.BadRequest();

        return folders.Dissolve(id, target.TargetId.Value) ? Results.NoContent() : Results.NotFound();
    }

    private static IResult CreateAccount(ArchiveAccountInput input, ArchiveAccountStore accounts)
    {
        var (status, account) = accounts.Create(input);
        return status switch
        {
            ArchiveAccountSaveStatus.Saved => Results.Created($"/api/accounts/{account!.Id}", account),
            ArchiveAccountSaveStatus.Conflict => Results.Conflict(),
            _ => Results.BadRequest()
        };
    }

    private static IResult UpdateAccount(long id, ArchiveAccountInput input, ArchiveAccountStore accounts)
    {
        return accounts.Update(id, input) switch
        {
            { Status: ArchiveAccountSaveStatus.Saved } => Results.NoContent(),
            { Status: ArchiveAccountSaveStatus.NotFound } => Results.NotFound(),
            { Status: ArchiveAccountSaveStatus.Conflict } => Results.Conflict(),
            _ => Results.BadRequest()
        };
    }

    private static async Task<IResult> TestAccount(
        long id,
        ArchiveAccountTester tester,
        CancellationToken cancellationToken)
    {
        return await tester.TestAsync(id, cancellationToken) is { } result
            ? Results.Ok(result)
            : Results.NotFound();
    }

    private static IResult CreateRule(MailRuleInput input, ArchiveRuleStore rules)
    {
        var (status, rule) = rules.Create(input);
        return status == MailRuleSaveStatus.Saved
            ? Results.Created($"/api/rules/{rule!.Id}", rule)
            : Results.BadRequest();
    }

    private static IResult UpdateRule(long id, MailRuleInput input, ArchiveRuleStore rules)
    {
        return rules.Update(id, input) switch
        {
            { Status: MailRuleSaveStatus.Saved } => Results.NoContent(),
            { Status: MailRuleSaveStatus.NotFound } => Results.NotFound(),
            _ => Results.BadRequest()
        };
    }

    private static IResult ExecuteRule(
        long id,
        HttpRequest request,
        ArchiveRuleStore rules,
        CancellationToken cancellationToken)
    {
        if (!request.HasJsonContentType()) return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

        return rules.Execute(id, cancellationToken) is { } appliedCount
            ? Results.Ok(new { AppliedCount = appliedCount })
            : Results.NotFound();
    }

    private static IResult ListMessages([AsParameters] ArchiveListQuery query, ArchiveQueries archive)
    {
        if (query.Search?.Length > MaxSearchLength || query.Offset < 0 || query.FolderId <= 0 ||
            query.Limit is < 1 or > ArchiveQueries.MaxPageSize ||
            !query.TryGetSystemFolderType(out var folderType) ||
            query.Sort is not (null or "receivedAt" or "subject" or "sender" or "sizeBytes" or "hasAttachments") ||
            query.Direction is not (null or "asc" or "desc"))
        {
            return Results.BadRequest();
        }

        var page = archive.ListMessages(query, folderType);
        return Results.Ok(new { page.Messages, page.Total, PageSize = query.Limit ?? ArchiveQueries.PageSize });
    }
}
