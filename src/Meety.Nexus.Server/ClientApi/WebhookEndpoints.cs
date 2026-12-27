using Meety.Nexus.Server.Accounts;
using Meety.Nexus.Server.Hosting;
using Meety.Nexus.Server.Messaging;
using Meety.Nexus.Server.Storage;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Meety.Nexus.Server.ClientApi;

/// <summary>Incoming webhooks of channels: owners make and remove them, members see them, and other programs post to their
/// address. The address is outside the API generations, so it stays the same.</summary>
public static class WebhookEndpoints
{
    /// <summary>Where programs post; the token follows.</summary>
    public const string HooksPath = "/hooks";

    /// <summary>A request to a webhook, with room for its text.</summary>
    public const int MaxPostBytes = 16 * 1024;

    /// <param name="Id">Stays the same.</param>
    /// <param name="Name">Shown as the author of its messages, with a sign that it is an app.</param>
    /// <param name="CreatedBy">The owner who made it; `null` if an administrator did, or once the account is deleted.</param>
    /// <param name="CreatedAt">When it was made.</param>
    /// <param name="LastUsedAt">Of its last message, to the minute; `null` before the first.</param>
    /// <param name="Picture">The version of its picture, or `null`: show letters then.</param>
    public sealed record WebhookItem(
        Guid Id, string Name, Person? CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset? LastUsedAt, string? Picture);

    /// <param name="Webhooks">Oldest first; removed ones are not listed.</param>
    /// <param name="OwnersCreate">Whether owners may make webhooks here; otherwise administrators do, or nobody.</param>
    public sealed record WebhooksAnswer(IReadOnlyList<WebhookItem> Webhooks, bool OwnersCreate);

    /// <param name="Name">1 to 80 visible characters on one line, such as `Build server`.</param>
    public sealed record CreateWebhookRequest(string? Name);

    /// <param name="Name">1 to 80 visible characters on one line.</param>
    public sealed record RenameWebhookRequest(string? Name);

    /// <param name="Url">The new address, with its secret: shown this once. The old address stopped working.</param>
    /// <param name="Token">The same secret alone, for `Authorization: Bearer`. Shown this once.</param>
    public sealed record NewAddressAnswer(string Url, string Token);

    /// <param name="Webhook">The new webhook.</param>
    /// <param name="Url">Its address, with its secret: shown this once, kept nowhere. Whoever has it can post in the channel.</param>
    /// <param name="Token">The same secret alone, for `Authorization: Bearer` on `POST /hooks`, which keeps it out of addresses
    /// that proxies log. Shown this once.</param>
    public sealed record NewWebhookAnswer(WebhookItem Webhook, string Url, string Token);

    /// <param name="Text">The message: the Markdown subset of messages, 1 to 4000 characters after trimming. Mentions work as
    /// in messages of people, `@channel` too.</param>
    /// <param name="ThreadId">To reply in the thread of this message of the channel.</param>
    /// <param name="RequestId">Optional; repeating it with the same text and thread answers with the first message, so a
    /// program may retry safely.</param>
    public sealed record PostRequest(string? Text, Guid? ThreadId = null, Guid? RequestId = null);

    /// <param name="Id">Of the message.</param>
    /// <param name="Sequence">Its place in the channel.</param>
    public sealed record PostAnswer(Guid Id, long Sequence);

    internal static void MapWebhookEndpoints(this RouteGroupBuilder api)
    {
        RouteGroupBuilder webhooks = api.MapGroup("/conversations/{id:guid}/webhooks").AddEndpointFilter(async (context, next) =>
            context.HttpContext.RequestServices.GetRequiredService<Conversations>().IsOn
                ? await next(context).ConfigureAwait(false)
                : OwnAccountEndpoints.Off("Messages are switched off."));
        webhooks.ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);

        webhooks.MapGet(string.Empty, ListAsync).WithName("Webhooks").WithSummary("The webhooks of a channel")
            .WithDescription("For every member: which programs post in the channel. Addresses are never shown again.")
            .Produces<WebhooksAnswer>().ProducesProblem(StatusCodes.Status409Conflict);
        webhooks.MapPost(string.Empty, CreateAsync).RequireRateLimiting(ClientLimits.Conversations).WithName("CreateWebhook")
            .WithSummary("Make a webhook for a channel")
            .WithDescription($"Owners only, at most {ChannelWebhook.MaxPerChannel} per channel. The answer has the address and its token once; "
                + "`POST …/token` replaces them. Where administrators make them: `403 webhooks-by-administrators`; switched off: `403 webhooks-off`.")
            .Produces<NewWebhookAnswer>(StatusCodes.Status201Created).ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict).ProducesProblem(StatusCodes.Status429TooManyRequests);
        webhooks.MapDelete("/{webhook:guid}", RemoveAsync).WithName("RemoveWebhook").WithSummary("Remove a webhook")
            .WithDescription("Owners only, whatever the setting. Its address stops working at once; its messages stay, shown with its "
                + "name as a removed app. Removing it again changes nothing.")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status409Conflict);
        webhooks.MapPatch("/{webhook:guid}", RenameAsync).RequireRateLimiting(ClientLimits.Conversations).WithName("RenameWebhook")
            .WithSummary("Rename a webhook")
            .WithDescription("Owners only, where owners make webhooks. Its messages show the new name; they come again as changed.")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
        webhooks.MapPost("/{webhook:guid}/token", ReplaceAddressAsync).RequireRateLimiting(ClientLimits.Conversations)
            .WithName("ReplaceWebhookAddress").WithSummary("Replace the address of a webhook")
            .WithDescription("Owners only, where owners make webhooks. A new address and token, shown this once; the old address stops working at "
                + "once (`404 webhook-not-found`). The webhook keeps its name, picture and messages.")
            .Produces<NewAddressAnswer>().ProducesProblem(StatusCodes.Status409Conflict).ProducesProblem(StatusCodes.Status429TooManyRequests);
        webhooks.MapPut("/{webhook:guid}/picture", SetPictureAsync).RequireRateLimiting(ClientLimits.Codes).DisableRequestLimit()
            .WithName("SetWebhookPicture").WithSummary("Set the picture of a webhook")
            .WithDescription($"Owners only, where owners make webhooks. The content is the file itself, as the own picture: PNG or JPEG, at most "
                + $"{PictureService.MaxBytes / 1024} KiB and {PictureFormat.MaxSide} x {PictureFormat.MaxSide} points; cut it to a square of 256 x 256. "
                + "Its messages come again as changed.")
            .Accepts<byte[]>(PictureFormat.Jpeg, PictureFormat.Png)
            .Produces<OwnAccountEndpoints.PictureAnswer>().ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
        webhooks.MapDelete("/{webhook:guid}/picture", RemovePictureAsync).WithName("RemoveWebhookPicture")
            .WithSummary("Remove the picture of a webhook")
            .WithDescription("Owners only, where owners make webhooks. Its messages show letters again. Removing it again changes nothing.")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status409Conflict);
        webhooks.MapGet("/{webhook:guid}/picture/{version}", PictureAsync).WithName("WebhookPicture").WithSummary("The picture of a webhook")
            .WithDescription("For members of the channel. `version` is `picture` of the webhook or of `app` in a message; the content for a version "
                + "never changes, so it can be kept.")
            .Produces<byte[]>(StatusCodes.Status200OK, PictureFormat.Jpeg, PictureFormat.Png);
    }

    private const string Bearer = "Bearer ";

    /// <summary>The address itself, or the token in the header: no sign-in, the token is the secret.</summary>
    internal static void MapHooks(this WebApplication app)
    {
        Described(app.MapPost(HooksPath + "/{token}", PostAsync), "PostToWebhook", "Post a message to a channel, as a program",
            "The address comes from making a webhook. The message shows the webhook's name as an app. An unknown, removed or mistyped "
            + "address is `404 webhook-not-found`; an archived channel `409 channel-archived`; a webhook that posts too much `429` with "
            + "`Retry-After`.");
        Described(app.MapPost(HooksPath, PostWithHeaderAsync), "PostToWebhookWithHeader", "Post a message to a channel, the token in a header",
            "As `POST /hooks/{token}`, with `Authorization: Bearer <token>` instead: the secret stays out of addresses, which proxies "
            + "often log. A missing, unknown or removed token is `404 webhook-not-found`.");
    }

    private static void Described(RouteHandlerBuilder hook, string name, string summary, string description) =>
        hook.At(Entrance.Client).AllowAnonymous().RequireRateLimiting(ClientLimits.Hooks)
            .WithMetadata(new RequestSizeLimitAttribute(MaxPostBytes))
            .WithName(name).WithSummary(summary).WithDescription(description)
            .Produces<PostAnswer>().ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge).ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

    private static async Task<IResult> ListAsync(Guid id, Webhooks webhooks, HttpContext context)
    {
        (ConversationOutcome outcome, IReadOnlyList<WebhookView> found) = await webhooks.ListAsync(context.Device(), id, context.RequestAborted)
            .ConfigureAwait(false);
        return outcome == ConversationOutcome.Done
            ? TypedResults.Ok(new WebhooksAnswer([.. found.Select(Item)], webhooks.OwnersCreate))
            : ConversationProblems.Refused(outcome);
    }

    private static async Task<IResult> CreateAsync(
        Guid id, CreateWebhookRequest? request, Webhooks webhooks, PublicAddress address, HttpContext context)
    {
        if (Webhooks.CleanName(request?.Name) is not { } name)
        {
            return InvalidName();
        }

        (ConversationOutcome outcome, WebhookView? made, string? token) = await webhooks.CreateAsync(context.Device(), id, name, context.RequestAborted)
            .ConfigureAwait(false);
        return outcome == ConversationOutcome.Done && made is not null && token is not null
            ? TypedResults.Json(new NewWebhookAnswer(Item(made), address.WebhookLink(token), token), statusCode: StatusCodes.Status201Created)
            : ConversationProblems.Refused(outcome);
    }

    private static async Task<IResult> RemoveAsync(Guid id, Guid webhook, Webhooks webhooks, HttpContext context)
    {
        ConversationOutcome outcome = await webhooks.RemoveAsync(context.Device(), id, webhook, context.RequestAborted).ConfigureAwait(false);
        return outcome == ConversationOutcome.Done ? TypedResults.NoContent() : ConversationProblems.Refused(outcome);
    }

    private static async Task<IResult> RenameAsync(Guid id, Guid webhook, RenameWebhookRequest? request, Webhooks webhooks, HttpContext context)
    {
        if (Webhooks.CleanName(request?.Name) is not { } name)
        {
            return InvalidName();
        }

        ConversationOutcome outcome = await webhooks.RenameAsync(context.Device(), id, webhook, name, context.RequestAborted).ConfigureAwait(false);
        return outcome == ConversationOutcome.Done ? TypedResults.NoContent() : ConversationProblems.Refused(outcome);
    }

    private static async Task<IResult> ReplaceAddressAsync(Guid id, Guid webhook, Webhooks webhooks, PublicAddress address, HttpContext context)
    {
        (ConversationOutcome outcome, string? token) = await webhooks.ReplaceAddressAsync(context.Device(), id, webhook, context.RequestAborted)
            .ConfigureAwait(false);
        return outcome == ConversationOutcome.Done && token is not null
            ? TypedResults.Ok(new NewAddressAnswer(address.WebhookLink(token), token))
            : ConversationProblems.Refused(outcome);
    }

    private static async Task<IResult> SetPictureAsync(Guid id, Guid webhook, Webhooks webhooks, HttpContext context)
    {
        byte[]? file = await OwnAccountEndpoints.ReadPictureAsync(context.Request, context.RequestAborted).ConfigureAwait(false);
        (ConversationOutcome outcome, string? version) = file is null
            ? (ConversationOutcome.InvalidPicture, null)
            : await webhooks.SetPictureAsync(context.Device(), id, webhook, file, context.RequestAborted).ConfigureAwait(false);
        return outcome == ConversationOutcome.Done && version is not null
            ? TypedResults.Ok(new OwnAccountEndpoints.PictureAnswer(version))
            : ConversationProblems.Refused(outcome);
    }

    private static async Task<IResult> RemovePictureAsync(Guid id, Guid webhook, Webhooks webhooks, HttpContext context)
    {
        ConversationOutcome outcome = await webhooks.RemovePictureAsync(context.Device(), id, webhook, context.RequestAborted).ConfigureAwait(false);
        return outcome == ConversationOutcome.Done ? TypedResults.NoContent() : ConversationProblems.Refused(outcome);
    }

    private static async Task<IResult> PictureAsync(Guid id, Guid webhook, string version, Webhooks webhooks, HttpContext context)
    {
        if (await webhooks.FindPictureAsync(context.Device(), id, webhook, version, context.RequestAborted).ConfigureAwait(false) is not { } file)
        {
            return OwnAccountEndpoints.NoPicture();
        }

        Pages.Keep(context);
        return TypedResults.Bytes(file.Content, file.Type);
    }

    private static Task<IResult> PostWithHeaderAsync(PostRequest? request, Webhooks webhooks, Conversations conversations, HttpContext context)
    {
        string header = context.Request.Headers.Authorization.ToString();
        // Without a token it answers as for an unknown one, which the tag refuses before the database.
        string token = header.StartsWith(Bearer, StringComparison.OrdinalIgnoreCase) ? header[Bearer.Length..].Trim() : string.Empty;
        return PostAsync(token, request, webhooks, conversations, context);
    }

    private static async Task<IResult> PostAsync(string token, PostRequest? request, Webhooks webhooks, Conversations conversations, HttpContext context)
    {
        if (!conversations.IsOn)
        {
            return OwnAccountEndpoints.Off("Messages are switched off.");
        }

        if (MessageContent.CleanText(request?.Text) is not { Length: > 0 } text)
        {
            return Problems.Create(StatusCodes.Status400BadRequest, Problems.InvalidMessage,
                $"Give `text`: 1 to {Message.MaxTextLength} characters after trimming.");
        }

        WebhookPost post = new(text, request!.ThreadId, request.RequestId ?? Guid.CreateVersion7());
        (ConversationOutcome outcome, Guid messageId, long sequence) = await webhooks.PostAsync(token, post, context.RequestAborted)
            .ConfigureAwait(false);
        return outcome switch
        {
            ConversationOutcome.Done => TypedResults.Ok(new PostAnswer(messageId, sequence)),
            ConversationOutcome.WebhookBusy => RequestLimits.TooMany(context, TimeSpan.FromSeconds(10)),
            _ => ConversationProblems.Refused(outcome),
        };
    }

    private static ProblemHttpResult InvalidName() => Problems.Create(StatusCodes.Status400BadRequest, Problems.InvalidName,
        $"A webhook needs a name with 1 to {ChannelWebhook.MaxNameLength} visible characters.");

    private static WebhookItem Item(WebhookView webhook) =>
        new(webhook.Id, webhook.Name, webhook.CreatedBy, webhook.CreatedAt, webhook.LastUsedAt, webhook.Picture);
}
