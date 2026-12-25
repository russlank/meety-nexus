using System.Buffers.Text;
using System.Text;
using Meety.Nexus.Server.Accounts;
using Meety.Nexus.Server.Hosting;
using Meety.Nexus.Server.Messaging;
using Meety.Nexus.Server.Storage;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Meety.Nexus.Server.ClientApi;

/// <summary>What only channels have: finding, creating, joining and archiving them. Everything else (messages, members,
/// leaving, renaming) goes through the conversation, whose kind is `channel`.</summary>
public static class ChannelEndpoints
{
    /// <param name="Id">The ID of its conversation.</param>
    /// <param name="Name">Unique in the installation, any case.</param>
    /// <param name="Channel">Visibility, topic, archive.</param>
    /// <param name="Members">How many.</param>
    /// <param name="Joined">Whether the own user is a member; then the conversation is in their list.</param>
    public sealed record ChannelSummaryItem(Guid Id, string Name, ConversationEndpoints.ChannelItem Channel, int Members, bool Joined);

    /// <param name="Channels">By name.</param>
    /// <param name="Next">Pass it as `after` for the next page; `null` on the last one.</param>
    public sealed record ChannelsAnswer(IReadOnlyList<ChannelSummaryItem> Channels, string? Next);

    /// <param name="Name">1 to 80 visible characters on one line, without a leading `#`; unique in the installation, any case.</param>
    /// <param name="Visibility">`public` (the default) or `private`.</param>
    /// <param name="Topic">Optional, one line of up to 250 characters.</param>
    /// <param name="History">`all` (the default of public channels) or `joined` (of private ones).</param>
    public sealed record CreateChannelRequest(string? Name, ChannelVisibility? Visibility = null, string? Topic = null, HistoryRule? History = null);

    /// <param name="Archived">`true` to archive, `false` to restore.</param>
    public sealed record ArchiveRequest(bool? Archived);

    internal static void MapChannelEndpoints(this RouteGroupBuilder api)
    {
        RouteGroupBuilder channels = api.MapGroup("/channels").AddEndpointFilter(async (context, next) =>
            context.HttpContext.RequestServices.GetRequiredService<Conversations>().IsOn
                ? await next(context).ConfigureAwait(false)
                : OwnAccountEndpoints.Off("Messages are switched off."));
        channels.ProducesProblem(StatusCodes.Status403Forbidden);

        channels.MapGet(string.Empty, FindAsync).RequireRateLimiting(ClientLimits.Search).WithName("Channels")
            .WithSummary("Find channels")
            .WithDescription($"Public channels and the own private ones, archived ones too, by name, {Channels.PageSize} at a time; with "
                + "`query`, those whose name contains it, any case.")
            .Produces<ChannelsAnswer>().ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status429TooManyRequests);
        channels.MapPost(string.Empty, CreateAsync).RequireRateLimiting(ClientLimits.Conversations).WithName("CreateChannel")
            .WithSummary("Create a channel")
            .WithDescription("The own user becomes its owner. Where administrators create the channels: `403 channels-by-administrators`. "
                + "A name that another channel has: `409 channel-name-taken`.")
            .Produces<ConversationEndpoints.ConversationAnswer>(StatusCodes.Status201Created).NamesCreated("The address of the conversation.")
            .ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
        channels.MapPost("/{id:guid}/membership", JoinAsync).RequireRateLimiting(ClientLimits.Conversations).WithName("JoinChannel")
            .WithSummary("Join a public channel")
            .WithDescription("The own user becomes a member and sees what the history rule allows. Joining again changes nothing. "
                + "Archived channels can be joined to read them. To leave, remove the own membership of the conversation.")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
        channels.MapPut("/{id:guid}/archived", ArchiveAsync).WithName("ArchiveChannel").WithSummary("Archive or restore a channel")
            .WithDescription("Owners only. An archived channel keeps its members and messages and can be read and found; nothing can be "
                + "written in it (`409 channel-archived`).")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> FindAsync(string? query, string? after, Channels channels, HttpContext context)
    {
        (string, Guid)? from = null;
        if (after is not null)
        {
            if (ParseCursor(after) is not { } cursor)
            {
                return Invalid("This is not a value of `next`.");
            }

            from = cursor;
        }

        if (query is { Length: > Conversation.MaxNameLength })
        {
            return Invalid($"A query has at most {Conversation.MaxNameLength} characters.");
        }

        IReadOnlyList<ChannelView> page = await channels.FindAsync(context.Device(), query, from, Channels.PageSize, context.RequestAborted)
            .ConfigureAwait(false);
        string? next = page.Count == Channels.PageSize ? Cursor(page[^1]) : null;
        return TypedResults.Ok(new ChannelsAnswer(
            [.. page.Select(channel => new ChannelSummaryItem(channel.Id, channel.Name, ConversationEndpoints.Item(channel.Facts)!, channel.Members, channel.Joined))],
            next));
    }

    private static async Task<IResult> CreateAsync(
        CreateChannelRequest? request, Channels channels, Conversations conversations, LinkGenerator links, HttpContext context)
    {
        if (request is null || ChannelNames.Clean(request.Name) is not { } name)
        {
            return ConversationProblems.InvalidName();
        }

        if (ChannelNames.CleanTopic(request.Topic) is not { } topic)
        {
            return ConversationEndpoints.InvalidTopic();
        }

        SignedInDevice device = context.Device();
        (ConversationOutcome outcome, Guid id) = await channels.CreateAsync(
            device, name, request.Visibility ?? ChannelVisibility.Public, topic, request.History, context.RequestAborted).ConfigureAwait(false);
        if (outcome != ConversationOutcome.Done)
        {
            return ConversationProblems.Refused(outcome);
        }

        return await conversations.GetAsync(device, id, context.RequestAborted).ConfigureAwait(false) is { } details
            ? TypedResults.Created(links.GetPathByName(context, "Conversation", new { id }), ConversationEndpoints.Answer(details))
            : ConversationProblems.NotFound();
    }

    private static async Task<IResult> JoinAsync(Guid id, Channels channels, HttpContext context) =>
        Done(await channels.JoinAsync(context.Device(), id, context.RequestAborted).ConfigureAwait(false));

    private static async Task<IResult> ArchiveAsync(Guid id, ArchiveRequest? request, Channels channels, HttpContext context) =>
        request?.Archived is not { } archived
            ? Invalid("Give `archived`.")
            : Done(await channels.ArchiveAsync(context.Device(), id, archived, context.RequestAborted).ConfigureAwait(false));

    private static IResult Done(ConversationOutcome outcome) =>
        outcome == ConversationOutcome.Done ? TypedResults.NoContent() : ConversationProblems.Refused(outcome);

    private static ProblemHttpResult Invalid(string detail) => Problems.Create(StatusCodes.Status400BadRequest, Problems.InvalidConversation, detail);

    /// <summary>The name key and ID of the last channel of a page, opaque to clients.</summary>
    private static string Cursor(ChannelView last) =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"{last.Id:N}{ChannelNames.Key(last.Name)}"));

    private static (string NameKey, Guid Id)? ParseCursor(string text)
    {
        if (text.Length > 512 || !Base64Url.IsValid(text))
        {
            return null;
        }

        string plain = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(text));
        return plain.Length > 32 && Guid.TryParseExact(plain[..32], "N", out Guid id) ? (plain[32..], id) : null;
    }
}
