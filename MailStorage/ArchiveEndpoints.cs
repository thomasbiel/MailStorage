namespace MailStorage;

internal static class ArchiveEndpoints
{
    private const int MaxSearchLength = 500;

    public static void MapArchiveEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/flags", (ArchiveQueries archive) => archive.GetFlags());
        api.MapPost("/flags", CreateFlag);
        api.MapPut("/flags/order", SaveFlagOrder);
        api.MapPut("/flags/{id:long}", RenameFlag);
        api.MapPost("/flags/{id:long}/dissolve", DissolveFlag);
        api.MapDelete("/flags/{id:long}", (long id, ArchiveFlagStore flags) =>
            flags.Delete(id) ? Results.NoContent() : Results.NotFound());

        api.MapGet("/accounts", (ArchiveQueries archive) => archive.GetAccounts());
        api.MapGet("/rules", (ArchiveRuleStore rules) => rules.GetAll());
        api.MapPost("/rules", CreateRule);
        api.MapPut("/rules/{id:long}", UpdateRule);
        api.MapPost("/rules/{id:long}/execute", ExecuteRule);
        api.MapDelete("/rules/{id:long}", (long id, ArchiveRuleStore rules) =>
            rules.Delete(id) ? Results.NoContent() : Results.NotFound());

        api.MapGet("/messages", ListMessages);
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

        api.MapPut("/messages/{id:long}/flags", (long id, FlagAssignment assignment, ArchiveQueries archive) =>
            !string.IsNullOrEmpty(assignment.Flag) && archive.AssignFlag(id, assignment.Flag)
                ? Results.NoContent()
                : Results.NotFound());

        api.MapPut("/messages/{id:long}/read", (long id, ArchiveQueries archive) =>
            archive.MarkRead(id) ? Results.NoContent() : Results.NotFound());
        api.MapDelete("/messages/{id:long}/read", (long id, ArchiveQueries archive) =>
            archive.MarkUnread(id) ? Results.NoContent() : Results.NotFound());

        api.MapPut("/messages/{id:long}/trash", (long id, ArchiveQueries archive) =>
            archive.MoveToTrash(id) ? Results.NoContent() : Results.NotFound());
    }

    private static IResult CreateFlag(ArchiveFlagName input, ArchiveFlagStore flags)
    {
        var name = input.GetValidName();
        if (name is null) return Results.BadRequest();

        return flags.Create(name) is { } id
            ? Results.Created($"/api/flags/{id}", new ArchiveFlag(
                name,
                Count: 0,
                UnreadCount: 0,
                Id: id))
            : Results.Conflict();
    }

    private static IResult RenameFlag(long id, ArchiveFlagName input, ArchiveFlagStore flags)
    {
        var name = input.GetValidName();
        if (name is null) return Results.BadRequest();

        return flags.Rename(id, name) switch
        {
            ArchiveFlagUpdate.Updated => Results.NoContent(),
            ArchiveFlagUpdate.NotFound => Results.NotFound(),
            _ => Results.Conflict()
        };
    }

    private static IResult SaveFlagOrder(ArchiveFlagOrder order, ArchiveFlagStore flags)
    {
        if (order.Ids is null) return Results.BadRequest();

        return flags.SaveOrder(order.Ids) ? Results.NoContent() : Results.Conflict();
    }

    private static IResult DissolveFlag(long id, ArchiveFlagTarget target, ArchiveFlagStore flags)
    {
        if (target.Trash)
        {
            if (target.TargetId is not null) return Results.BadRequest();

            return flags.DissolveToTrash(id) ? Results.NoContent() : Results.NotFound();
        }

        if (target.TargetId is not > 0 || target.TargetId == id) return Results.BadRequest();

        return flags.Dissolve(id, target.TargetId.Value) ? Results.NoContent() : Results.NotFound();
    }

    private static IResult CreateRule(FlagRuleInput input, ArchiveRuleStore rules)
    {
        var (status, rule) = rules.Create(input);
        return status == FlagRuleSaveStatus.Saved
            ? Results.Created($"/api/rules/{rule!.Id}", rule)
            : Results.BadRequest();
    }

    private static IResult UpdateRule(long id, FlagRuleInput input, ArchiveRuleStore rules)
    {
        return rules.Update(id, input) switch
        {
            { Status: FlagRuleSaveStatus.Saved } => Results.NoContent(),
            { Status: FlagRuleSaveStatus.NotFound } => Results.NotFound(),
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
        if (query.Search?.Length > MaxSearchLength || query.Offset < 0 ||
            query.Sort is not (null or "receivedAt" or "subject" or "sender" or "sizeBytes") ||
            query.Direction is not (null or "asc" or "desc"))
        {
            return Results.BadRequest();
        }

        var page = archive.ListMessages(query);
        return Results.Ok(new { page.Messages, page.Total, PageSize = ArchiveQueries.PageSize });
    }
}
