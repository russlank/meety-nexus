using Meety.Nexus.Server.Administration;
using Meety.Nexus.Server.Hosting;
using Meety.Nexus.Server.Messaging;
using Meety.Nexus.Server.Storage;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Meety.Nexus.Server.AdminApi;

/// <summary>Channels: their names, members and state, never their messages.</summary>
public static class ChannelAdministrationEndpoints
{
    /// <param name="Channels">By name.</param>
    /// <param name="Next">Pass it as `after` for the next page; `null` on the last one.</param>
    public sealed record ChannelListAnswer(IReadOnlyList<ChannelInfo> Channels, string? Next);

    /// <param name="Name">1 to 80 visible characters on one line, without a leading `#`; unique in any case.</param>
    /// <param name="Owner">The user who runs it; they become its first member.</param>
    /// <param name="Visibility">`public` (the default) or `private`.</param>
    /// <param name="Topic">One line of up to 250 characters.</param>
    /// <param name="JoinsNewUsers">New users join it when their account is created.</param>
    public sealed record NewChannelRequest(
        string? Name, Guid? Owner, ChannelVisibility? Visibility = null, string? Topic = null, bool JoinsNewUsers = false);

    /// <summary>Only what is named changes.</summary>
    /// <param name="Name">New name, unique in any case.</param>
    /// <param name="Topic">One line of up to 250 characters; `""` removes it.</param>
    /// <param name="JoinsNewUsers">Whether new users join it. Those who have accounts already do not.</param>
    /// <param name="Archived">`true` archives (read-only, still found), `false` restores.</param>
    public sealed record ChannelChangeRequest(string? Name = null, string? Topic = null, bool? JoinsNewUsers = null, bool? Archived = null);

    internal static void MapChannelAdministrationEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/channels", ListAsync).WithName("AdminChannels").WithSummary($"Channels by name, {ChannelAdministration.PageSize} at a time")
            .WithDescription("Public and private ones, archived too. `search`: a part of the name. Never their messages.")
            .Produces<ChannelListAnswer>().ProducesProblem(StatusCodes.Status400BadRequest);
        api.MapPost("/channels", CreateAsync).WithName("AdminCreateChannel").WithSummary("Create a channel for a user")
            .WithDescription("Whatever users may create; the owner becomes its first member.")
            .Produces<ChannelInfo>(StatusCodes.Status201Created).ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        RouteGroupBuilder channel = api.MapGroup("/channels/{id:guid}");
        channel.ProducesProblem(StatusCodes.Status404NotFound);
        channel.MapGet(string.Empty, FindAsync).WithName("AdminChannel").WithSummary("One channel").Produces<ChannelInfo>();
        channel.MapPatch(string.Empty, ChangeAsync).WithName("AdminChangeChannel").WithSummary("Rename, change the topic, archive or restore a channel")
            .WithDescription("Its members are told as for a change by an owner.")
            .Produces<ChannelInfo>().ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status409Conflict);
        channel.MapPut("/owners/{user:guid}", MakeOwnerAsync).WithName("AdminMakeChannelOwner").WithSummary("Make a user owner of a channel")
            .WithDescription("Adds them first if they are not a member; they see what the history rule allows.")
            .Produces<ChannelInfo>().ProducesProblem(StatusCodes.Status409Conflict);
        channel.MapDelete(string.Empty, DeleteAsync).WithName("AdminDeleteChannel").WithSummary("Delete a channel for everybody")
            .WithDescription("With its messages, threads, reactions and files; archiving keeps them. Needs a confirmation.")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> ListAsync(string? search, string? after, ChannelAdministration channels, CancellationToken cancellationToken)
    {
        (string, Guid)? from = null;
        if (after is not null)
        {
            if (ChannelNames.ParseCursor(after) is not { } cursor)
            {
                return Invalid(Problems.InvalidSearch, "This is not a value of `next`.");
            }

            from = cursor;
        }

        if (search is { Length: > Conversation.MaxNameLength })
        {
            return Invalid(Problems.InvalidSearch, $"Search for up to {Conversation.MaxNameLength} characters of a name.");
        }

        (IReadOnlyList<ChannelInfo> page, bool more) = await channels.ListAsync(search, from, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(new ChannelListAnswer(page, more ? ChannelNames.Cursor(page[^1].Id, page[^1].Name) : null));
    }

    private static async Task<IResult> FindAsync(Guid id, ChannelAdministration channels, CancellationToken cancellationToken) =>
        await channels.FindAsync(id, cancellationToken).ConfigureAwait(false) is { } found ? TypedResults.Ok(found) : Refused(ChannelAdministrationOutcome.UnknownChannel);

    private static async Task<IResult> CreateAsync(NewChannelRequest request, ChannelAdministration channels, HttpContext context, CancellationToken cancellationToken)
    {
        if (ChannelNames.Clean(request.Name) is not { } name)
        {
            return InvalidName();
        }

        if (ChannelNames.CleanTopic(request.Topic) is not { } topic)
        {
            return InvalidTopic();
        }

        if (request.Owner is not { } owner)
        {
            return Invalid(Problems.InvalidConversation, "Give `owner`, a user ID.");
        }

        (ChannelAdministrationOutcome outcome, Guid id) = await channels.CreateAsync(
            context.Actor(), name, request.Visibility ?? ChannelVisibility.Public, topic, owner, request.JoinsNewUsers, cancellationToken).ConfigureAwait(false);
        return outcome is ChannelAdministrationOutcome.Done && await channels.FindAsync(id, cancellationToken).ConfigureAwait(false) is { } created
            ? TypedResults.Json(created, statusCode: StatusCodes.Status201Created)
            : Refused(outcome);
    }

    private static async Task<IResult> ChangeAsync(
        Guid id, ChannelChangeRequest request, ChannelAdministration channels, HttpContext context, CancellationToken cancellationToken)
    {
        string? name = null;
        if (request.Name is not null && (name = ChannelNames.Clean(request.Name)) is null)
        {
            return InvalidName();
        }

        string? topic = null;
        if (request.Topic is not null && (topic = ChannelNames.CleanTopic(request.Topic)) is null)
        {
            return InvalidTopic();
        }

        ChannelAdministrationOutcome outcome = await channels.ChangeAsync(
            context.Actor(), id, new ChannelChange(name, topic, request.JoinsNewUsers, request.Archived), cancellationToken).ConfigureAwait(false);
        return outcome is ChannelAdministrationOutcome.Done ? await FindAsync(id, channels, cancellationToken).ConfigureAwait(false) : Refused(outcome);
    }

    private static async Task<IResult> MakeOwnerAsync(Guid id, Guid user, ChannelAdministration channels, HttpContext context, CancellationToken cancellationToken)
    {
        ChannelAdministrationOutcome outcome = await channels.MakeOwnerAsync(context.Actor(), id, user, cancellationToken).ConfigureAwait(false);
        return outcome is ChannelAdministrationOutcome.Done ? await FindAsync(id, channels, cancellationToken).ConfigureAwait(false) : Refused(outcome);
    }

    private static async Task<IResult> DeleteAsync(Guid id, ChannelAdministration channels, HttpContext context, CancellationToken cancellationToken)
    {
        ChannelAdministrationOutcome outcome = await channels.DeleteAsync(context.Actor(), id, cancellationToken).ConfigureAwait(false);
        return outcome is ChannelAdministrationOutcome.Done ? TypedResults.NoContent() : Refused(outcome);
    }

    private static ProblemHttpResult Refused(ChannelAdministrationOutcome outcome) => outcome switch
    {
        ChannelAdministrationOutcome.UnknownChannel => Problems.Create(StatusCodes.Status404NotFound, Problems.ConversationNotFound, "There is no such channel."),
        ChannelAdministrationOutcome.UnknownUser => Problems.Create(StatusCodes.Status404NotFound, Problems.UserNotFound, "There is no such user, or it is disabled."),
        ChannelAdministrationOutcome.NameTaken => Problems.Create(StatusCodes.Status409Conflict, Problems.ChannelNameTaken, "Another channel has this name."),
        ChannelAdministrationOutcome.TooManyMembers => Problems.Create(StatusCodes.Status409Conflict, Problems.TooManyMembers, "The channel has as many members as the server allows."),
        _ => throw new ArgumentOutOfRangeException(nameof(outcome)),
    };

    private static ProblemHttpResult Invalid(string type, string detail) => Problems.Create(StatusCodes.Status400BadRequest, type, detail);

    private static ProblemHttpResult InvalidName() => Invalid(Problems.InvalidName, ChannelNames.Rule);

    private static ProblemHttpResult InvalidTopic() =>
        Invalid(Problems.InvalidConversation, $"A topic is one line of up to {Conversation.MaxTopicLength} characters.");
}
