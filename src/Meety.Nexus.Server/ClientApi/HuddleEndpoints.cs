using Meety.Nexus.Server.Accounts;
using Meety.Nexus.Server.Hosting;
using Meety.Nexus.Server.Huddles;
using Meety.Nexus.Server.Meetings;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Meety.Nexus.Server.ClientApi;

/// <summary>Huddles: meetings that members of a group or channel start, join and leave without ringing.</summary>
public static class HuddleEndpoints
{
    internal static void MapHuddleEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/conversations/{id:guid}/huddle", StartAsync).RequireRateLimiting(ClientLimits.Huddles)
            .WithName("StartHuddle").WithSummary("Start a huddle in a group or channel, or find the one that runs there")
            .WithDescription("Every member may start one; at most one runs in a conversation. `201` with a new one, once its meeting is there; "
                + "`200` with the one that starts or runs already. Nobody rings: members see it in the conversation (`activeHuddle`), and "
                + "those who want all messages get a quiet notification. Join it with `POST /huddles/{id}/join`.")
            .Produces<ConversationEndpoints.HuddleItem>().Produces<ConversationEndpoints.HuddleItem>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict).ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        api.MapPost("/huddles/{id:guid}/join", JoinAsync).WithName("JoinHuddle").WithSummary("A link of this device's own to a running huddle")
            .WithDescription("For members, from every device. Each request is a new link and a connection of its own; open it right away, it can "
                + "be used to enter for 15 minutes. Leaving is leaving the meeting; the huddle goes on until it is empty.")
            .Produces<CallEndpoints.JoinAnswer>().ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict).ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        api.MapPost("/huddles/{id:guid}/join-elsewhere", ElsewhereAsync).RequireRateLimiting(ClientLimits.MediaCredentials)
            .WithName("JoinHuddleElsewhere").WithSummary("A personal link to a running huddle for another browser, which needs no Nexus")
            .WithDescription("As for calls: the same user, everything off, valid to enter for 5 minutes. Anyone with it can join as the user meanwhile.")
            .Produces<CallEndpoints.ElsewhereAnswer>().ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict).ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        api.MapPost("/huddles/{id:guid}/media-credentials", CredentialsAsync).RequireRateLimiting(ClientLimits.MediaCredentials)
            .WithName("HuddleMediaCredentials").WithSummary("Enter a running huddle with a client of your own")
            .WithDescription("Instead of the link, under the same conditions. Ask right before entering: each request is a connection of its own.")
            .Produces<CallEndpoints.MediaCredentialsAnswer>().ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict).ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        api.MapPost("/huddles/{id:guid}/end", EndAsync).WithName("EndHuddle").WithSummary("End a huddle for everybody")
            .WithDescription("Owners of the conversation only. Everybody in it is disconnected; the conversation gets its history entry.")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        api.MapPost("/huddles/{id:guid}/guest-links", CreateGuestLinkAsync).RequireRateLimiting(ClientLimits.GuestLinks)
            .WithName("CreateGuestLink").WithSummary("A link that lets guests into the huddle")
            .WithDescription("For members who are in the huddle now (`403 not-in-huddle` otherwise). Each request is a new link; several guests "
                + "can use it until `expiresAt`, never after the huddle. A guest opens it in a browser and gives a name; the others see it "
                + "with \"(guest)\" after it. Where the server lets no guests in: `403 guests-off`.")
            .Produces<GuestLinkAnswer>(StatusCodes.Status201Created).ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
        api.MapDelete("/huddles/{id:guid}/guest-links", WithdrawGuestLinksAsync).WithName("WithdrawGuestLinks")
            .WithSummary("Withdraw every guest link of the huddle")
            .WithDescription("For members who are in the huddle now. Guests who are in it stay.")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        api.MapDelete("/huddles/{id:guid}/guests", RemoveGuestsAsync).WithName("RemoveGuests")
            .WithSummary("Withdraw the guest links and disconnect every guest")
            .WithDescription(
                "For members who are in the huddle now. 204 once each guest that Meety listed is disconnected; "
                + "503 guest-removal-unconfirmed when that is not known: the links are withdrawn all the same, and asking again is safe.")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
    }

    /// <summary>The guest page: no account, only the link from a member. Mapped outside the signed-in group.</summary>
    internal static void MapGuestEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/guests/link", InspectAsync).AllowAnonymous().RequireRateLimiting(ClientLimits.Guests)
            .WithName("GuestLink").WithSummary("Where a guest link leads, before the guest gives a name")
            .WithDescription("`token` is the part after `#guest=` of the link. A link that is unknown, expired, withdrawn, or of a huddle "
                + "that is over is `404 guest-link-not-valid`, whichever it is.")
            .Produces<GuestLinkInfoAnswer>().ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status429TooManyRequests);
        api.MapPost("/guests/admissions", AdmitGuestAsync).AllowAnonymous().RequireRateLimiting(ClientLimits.Guests)
            .WithName("AdmitGuest").WithSummary("Let a guest into a huddle")
            .WithDescription("With the token of a guest link and the name the guest typed (1 to 50 characters). The answer is a link for "
                + "Meety's page: open it at once. The guest enters with camera and microphone off, after Meety's \"Ready to join?\". "
                + "Guests come only while a member is in the huddle; `409 huddle-guests-full` when it has as many as it may.")
            .Produces<GuestAdmissionAnswer>().ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict).ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
    }

    /// <param name="Link">For the guests: anyone with it can enter until it expires.</param>
    /// <param name="ExpiresAt">Until then it can be used to enter.</param>
    public sealed record GuestLinkAnswer(string Link, DateTimeOffset ExpiresAt);

    /// <param name="Token">From the link, after `#guest=`.</param>
    public sealed record GuestLinkRequest(string? Token);

    /// <param name="Title">The name of the channel (with `#`) or group; `null` for a group without a name.</param>
    public sealed record GuestLinkInfoAnswer(string? Title);

    /// <param name="Token">From the link, after `#guest=`.</param>
    /// <param name="Name">What the others see, with "(guest)" after it.</param>
    public sealed record GuestAdmissionRequest(string? Token, string? Name);

    /// <param name="Link">Meety's page for this guest; open it at once.</param>
    /// <param name="ExpiresInSeconds">How long it can be used to enter.</param>
    public sealed record GuestAdmissionAnswer(string Link, int ExpiresInSeconds);

    private static async Task<IResult> CreateGuestLinkAsync(Guid id, HuddleGuests guests, HttpContext context)
    {
        (GuestOutcome outcome, GuestLink? link) = await guests.CreateLinkAsync(context.Device(), id, context.RequestAborted).ConfigureAwait(false);
        return link is null ? GuestRefused(outcome) : TypedResults.Created((string?)null, new GuestLinkAnswer(link.Link, link.ExpiresAt));
    }

    private static async Task<IResult> WithdrawGuestLinksAsync(Guid id, HuddleGuests guests, HttpContext context)
    {
        GuestOutcome outcome = await guests.WithdrawLinksAsync(context.Device(), id, context.RequestAborted).ConfigureAwait(false);
        return outcome is GuestOutcome.Done ? TypedResults.NoContent() : GuestRefused(outcome);
    }

    private static async Task<IResult> RemoveGuestsAsync(Guid id, HuddleGuests guests, HttpContext context)
    {
        GuestOutcome outcome = await guests.RemoveGuestsAsync(context.Device(), id, context.RequestAborted).ConfigureAwait(false);
        return outcome is GuestOutcome.Done ? TypedResults.NoContent() : GuestRefused(outcome);
    }

    private static async Task<IResult> InspectAsync(GuestLinkRequest? request, HuddleGuests guests, HttpContext context)
    {
        (GuestOutcome outcome, string? title) = await guests.InspectAsync(request?.Token, context.RequestAborted).ConfigureAwait(false);
        return outcome is GuestOutcome.Done ? TypedResults.Ok(new GuestLinkInfoAnswer(title)) : GuestRefused(outcome);
    }

    private static async Task<IResult> AdmitGuestAsync(GuestAdmissionRequest? request, HuddleGuests guests, HttpContext context)
    {
        (GuestOutcome outcome, AdmissionAnswer? admission) = await guests.AdmitAsync(request?.Token, request?.Name, context.RequestAborted)
            .ConfigureAwait(false);
        return admission?.Link is { } link
            ? TypedResults.Ok(new GuestAdmissionAnswer(link, (int)HuddleGuests.AdmissionLifetime.TotalSeconds))
            : GuestRefused(outcome is GuestOutcome.Done ? GuestOutcome.Unavailable : outcome);
    }

    private static ProblemHttpResult GuestRefused(GuestOutcome outcome) => outcome switch
    {
        GuestOutcome.NotFound => Problems.Create(StatusCodes.Status404NotFound, Problems.HuddleNotFound, "There is no such huddle."),
        GuestOutcome.Off => Problems.Create(StatusCodes.Status403Forbidden, Problems.GuestsOff, "Guests are switched off."),
        GuestOutcome.Over => Problems.Create(StatusCodes.Status409Conflict, Problems.HuddleOver, "The huddle is over."),
        GuestOutcome.NotInHuddle => Problems.Create(StatusCodes.Status403Forbidden, Problems.NotInHuddle, "Join the huddle first."),
        GuestOutcome.LinkNotValid => Problems.Create(StatusCodes.Status404NotFound, Problems.GuestLinkNotValid, "This link cannot be used now."),
        GuestOutcome.Full => Problems.Create(StatusCodes.Status409Conflict, Problems.HuddleGuestsFull, "The huddle has no place for more guests."),
        GuestOutcome.InvalidName => Problems.Create(StatusCodes.Status400BadRequest, Problems.InvalidName, "A name needs 1 to 50 visible characters."),
        GuestOutcome.RemovalUnconfirmed => Problems.Create(
            StatusCodes.Status503ServiceUnavailable, Problems.GuestRemovalUnconfirmed,
            "The guest links are withdrawn, but not every guest is known to have left. Try again."),
        _ => Problems.Create(StatusCodes.Status503ServiceUnavailable, Problems.Unavailable, "Not available at the moment. Try again."),
    };

    private static async Task<IResult> StartAsync(Guid id, HuddleService huddles, HttpContext context)
    {
        HuddleResult result = await huddles.StartAsync(context.Device(), id, context.RequestAborted).ConfigureAwait(false);
        if (result.Outcome is not HuddleOutcome.Done || result.Huddle is null)
        {
            return Refused(result.Outcome is HuddleOutcome.Done ? HuddleOutcome.Over : result.Outcome, context, conversation: true);
        }

        ConversationEndpoints.HuddleItem item = ConversationEndpoints.Item(result.Huddle)!;
        return result.Created ? TypedResults.Created((string?)null, item) : TypedResults.Ok(item);
    }

    private static async Task<IResult> JoinAsync(Guid id, CallEndpoints.JoinRequest? request, HuddleJoining joining, HttpContext context)
    {
        HuddleJoinOutcome joined = await joining.JoinAsync(context.Device(), id, request?.OnLeave ?? Departure.Close, context.RequestAborted).ConfigureAwait(false);
        return joined.Admission is null ? Refused(joined.Outcome, context)
            : joined.Admission.Link is { } link
                ? TypedResults.Ok(new CallEndpoints.JoinAnswer(link, joined.Additional, (int)MeetingJoining.LinkLifetime.TotalSeconds))
            : CallEndpoints.NotAdmitted(joined.Admission, context, "Not available at the moment. Try again.");
    }

    private static async Task<IResult> ElsewhereAsync(Guid id, HuddleJoining joining, HttpContext context)
    {
        HuddleJoinOutcome joined = await joining.ElsewhereAsync(context.Device(), id, context.RequestAborted).ConfigureAwait(false);
        return joined.Admission is null ? Refused(joined.Outcome, context)
            : joined.Admission.Link is { } link ? TypedResults.Ok(new CallEndpoints.ElsewhereAnswer(link, (int)MeetingJoining.ElsewhereLifetime.TotalSeconds))
            : CallEndpoints.NotAdmitted(joined.Admission, context, "Not available at the moment. Try again.");
    }

    private static async Task<IResult> CredentialsAsync(Guid id, HuddleJoining joining, HttpContext context)
    {
        HuddleJoinOutcome joined = await joining.CredentialsAsync(context.Device(), id, context.RequestAborted).ConfigureAwait(false);
        return joined.Admission is null ? Refused(joined.Outcome, context)
            : joined.Admission.Credentials is { } credentials
                ? TypedResults.Ok(new CallEndpoints.MediaCredentialsAnswer(credentials.ServerUrl, credentials.AccessToken, credentials.ExpiresInSeconds))
            : CallEndpoints.NotAdmitted(joined.Admission, context, "Not available at the moment. Try again, or open the link.");
    }

    private static async Task<IResult> EndAsync(Guid id, HuddleService huddles, HttpContext context)
    {
        HuddleOutcome outcome = await huddles.EndAsync(context.Device(), id, context.RequestAborted).ConfigureAwait(false);
        return outcome is HuddleOutcome.Done ? TypedResults.NoContent() : Refused(outcome, context);
    }

    private static ProblemHttpResult Refused(HuddleOutcome outcome, HttpContext context, bool conversation = false)
    {
        if (outcome is HuddleOutcome.Starting)
        {
            context.Response.Headers.RetryAfter = "1";
        }

        return outcome switch
        {
            HuddleOutcome.NotFound when conversation => Problems.Create(StatusCodes.Status404NotFound, Problems.ConversationNotFound, "There is no such conversation."),
            HuddleOutcome.NotFound => Problems.Create(StatusCodes.Status404NotFound, Problems.HuddleNotFound, "There is no such huddle."),
            HuddleOutcome.Direct => Problems.Create(StatusCodes.Status409Conflict, Problems.DirectConversation, "Direct conversations have calls, not huddles."),
            HuddleOutcome.ChannelArchived => Problems.Create(StatusCodes.Status409Conflict, Problems.ChannelArchived, "The channel is archived."),
            HuddleOutcome.Off => Problems.Create(StatusCodes.Status403Forbidden, Problems.HuddlesOff, "Huddles are switched off."),
            HuddleOutcome.Over => Problems.Create(StatusCodes.Status409Conflict, Problems.HuddleOver, "The huddle is over."),
            HuddleOutcome.Starting => Problems.Create(StatusCodes.Status409Conflict, Problems.HuddleStarting, "The huddle is starting. Try again in a moment."),
            HuddleOutcome.OwnersOnly => Problems.Create(StatusCodes.Status409Conflict, Problems.OwnersOnly, "Only owners of the conversation can end it."),
            HuddleOutcome.NoFreeMeeting => Problems.Create(StatusCodes.Status503ServiceUnavailable, Problems.NoFreeMeeting, "No meeting is free at the moment. Try again later."),
            _ => Problems.Create(StatusCodes.Status503ServiceUnavailable, Problems.Unavailable, "Not available at the moment. Try again."),
        };
    }
}
