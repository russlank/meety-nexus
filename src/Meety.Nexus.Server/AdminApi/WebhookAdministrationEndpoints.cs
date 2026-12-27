using Meety.Nexus.Server.Administration;
using Meety.Nexus.Server.Hosting;
using Meety.Nexus.Server.Messaging;
using Meety.Nexus.Server.Storage;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Meety.Nexus.Server.AdminApi;

/// <summary>Incoming webhooks of all channels: where they post and who made them, never what they posted or their
/// addresses after they were made.</summary>
public static class WebhookAdministrationEndpoints
{
    /// <param name="Webhooks">Oldest first; removed ones are not listed.</param>
    /// <param name="Next">Pass it as `after` for the next page; `null` on the last one.</param>
    public sealed record WebhookListAnswer(IReadOnlyList<WebhookInfo> Webhooks, Guid? Next);

    /// <param name="Name">1 to 80 visible characters on one line, shown as the author of its messages.</param>
    public sealed record NewWebhookRequest(string? Name);

    /// <param name="Webhook">The new webhook.</param>
    /// <param name="Url">Its address, with its secret: shown this once. Whoever has it can post in the channel.</param>
    /// <param name="Token">The same secret alone, for `Authorization: Bearer` on `POST /hooks`. Shown this once.</param>
    public sealed record MadeWebhookAnswer(WebhookInfo Webhook, string Url, string Token);

    /// <param name="Name">1 to 80 visible characters on one line.</param>
    public sealed record RenameWebhookRequest(string? Name);

    /// <param name="Url">The new address, with its secret: shown this once. The old address stopped working.</param>
    /// <param name="Token">The same secret alone, for `Authorization: Bearer`. Shown this once.</param>
    public sealed record NewAddressAnswer(string Url, string Token);

    internal static void MapWebhookAdministrationEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/webhooks", ListAsync).WithName("AdminWebhooks").WithSummary($"Webhooks of all channels, {WebhookAdministration.PageSize} at a time")
            .WithDescription("`olderKey`: its address is signed with a previous signing key and stops working when that key is removed.")
            .Produces<WebhookListAnswer>();
        api.MapPost("/channels/{id:guid}/webhooks", CreateAsync).WithName("AdminCreateWebhook").WithSummary("Make a webhook for a channel")
            .WithDescription($"Whatever owners may do, unless webhooks are off; at most {ChannelWebhook.MaxPerChannel} per channel. The answer has the address and its token once.")
            .Produces<MadeWebhookAnswer>(StatusCodes.Status201Created).ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        api.MapDelete("/webhooks/{id:guid}", RemoveAsync).WithName("AdminRemoveWebhook").WithSummary("Remove a webhook")
            .WithDescription("Its address stops working at once; its messages stay, shown as from a removed app.")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);
        api.MapPatch("/webhooks/{id:guid}", RenameAsync).WithName("AdminRenameWebhook").WithSummary("Rename a webhook")
            .WithDescription("Whatever owners may do, unless webhooks are off. Its messages show the new name.")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        api.MapPost("/webhooks/{id:guid}/token", ReplaceAddressAsync).WithName("AdminReplaceWebhookAddress").WithSummary("Replace the address of a webhook")
            .WithDescription("Unless webhooks are off. A new address and token, shown this once; the old address stops working at once.")
            .Produces<NewAddressAnswer>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> RenameAsync(
        Guid id, RenameWebhookRequest request, WebhookAdministration webhooks, HttpContext context, CancellationToken cancellationToken)
    {
        if (Webhooks.CleanName(request.Name) is not { } name)
        {
            return Problems.Create(StatusCodes.Status400BadRequest, Problems.InvalidName,
                $"A webhook needs a name with 1 to {ChannelWebhook.MaxNameLength} visible characters.");
        }

        ConversationOutcome outcome = await webhooks.RenameAsync(context.Actor(), id, name, cancellationToken).ConfigureAwait(false);
        return outcome == ConversationOutcome.Done ? TypedResults.NoContent() : Refused(outcome);
    }

    private static async Task<IResult> ReplaceAddressAsync(
        Guid id, WebhookAdministration webhooks, PublicAddress address, HttpContext context, CancellationToken cancellationToken)
    {
        (ConversationOutcome outcome, string? token) = await webhooks.ReplaceAddressAsync(context.Actor(), id, cancellationToken).ConfigureAwait(false);
        return outcome == ConversationOutcome.Done && token is not null
            ? TypedResults.Ok(new NewAddressAnswer(address.WebhookLink(token), token))
            : Refused(outcome);
    }

    private static async Task<IResult> ListAsync(Guid? after, WebhookAdministration webhooks, CancellationToken cancellationToken)
    {
        (IReadOnlyList<WebhookInfo> page, bool more) = await webhooks.ListAllAsync(after, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(new WebhookListAnswer(page, more ? page[^1].Id : null));
    }

    private static async Task<IResult> CreateAsync(
        Guid id, NewWebhookRequest request, WebhookAdministration webhooks, PublicAddress address, HttpContext context, CancellationToken cancellationToken)
    {
        if (Webhooks.CleanName(request.Name) is not { } name)
        {
            return Problems.Create(StatusCodes.Status400BadRequest, Problems.InvalidName,
                $"A webhook needs a name with 1 to {ChannelWebhook.MaxNameLength} visible characters.");
        }

        (ConversationOutcome outcome, Guid made, string? token) = await webhooks.CreateAsync(context.Actor(), id, name, cancellationToken).ConfigureAwait(false);
        if (outcome != ConversationOutcome.Done || token is null)
        {
            return Refused(outcome);
        }

        (IReadOnlyList<WebhookInfo> found, _) = await webhooks.ListAllAsync(after: null, cancellationToken, only: made).ConfigureAwait(false);
        return TypedResults.Json(new MadeWebhookAnswer(found[0], address.WebhookLink(token), token), statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> RemoveAsync(Guid id, WebhookAdministration webhooks, HttpContext context, CancellationToken cancellationToken) =>
        await webhooks.RemoveAsync(context.Actor(), id, cancellationToken).ConfigureAwait(false)
            ? TypedResults.NoContent()
            : Problems.Create(StatusCodes.Status404NotFound, Problems.WebhookNotFound, "There is no such webhook.");

    private static ProblemHttpResult Refused(ConversationOutcome outcome) => outcome switch
    {
        ConversationOutcome.NotFound or ConversationOutcome.NotAChannel =>
            Problems.Create(StatusCodes.Status404NotFound, Problems.ConversationNotFound, "There is no such channel."),
        ConversationOutcome.Archived => Problems.Create(StatusCodes.Status409Conflict, Problems.ChannelArchived, "The channel is archived."),
        ConversationOutcome.TooManyWebhooks => Problems.Create(StatusCodes.Status409Conflict, Problems.TooManyWebhooks,
            $"A channel has at most {ChannelWebhook.MaxPerChannel} webhooks."),
        ConversationOutcome.WebhooksOff => Problems.Create(StatusCodes.Status403Forbidden, Problems.WebhooksOff, "Webhooks are switched off."),
        ConversationOutcome.WebhookNotFound => Problems.Create(StatusCodes.Status404NotFound, Problems.WebhookNotFound, "There is no such webhook."),
        _ => throw new ArgumentOutOfRangeException(nameof(outcome)),
    };
}
