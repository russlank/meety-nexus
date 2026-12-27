using Meety.Nexus.Server.Accounts;
using Meety.Nexus.Server.Messaging;
using Meety.Nexus.Server.Storage;
using Microsoft.EntityFrameworkCore;

namespace Meety.Nexus.Server.Administration;

/// <summary>A webhook as administrators see it: where it posts and who made it, never what it posted or its address.
/// <c>CreatedBy</c> and <c>CreatedByName</c> (the login name) are the owner who made it, <c>null</c> if an administrator
/// did. <c>OlderKey</c>: its address is signed with a key that is not the current one, so it stops working when that key is
/// no longer configured.</summary>
public sealed record WebhookInfo(
    Guid Id, Guid ChannelId, string ChannelName, string Name, Guid? CreatedBy, string? CreatedByName, DateTimeOffset CreatedAt,
    DateTimeOffset? LastUsedAt, bool OlderKey);

/// <summary>What administrators do with incoming webhooks of all channels: list, make and remove them, each audited. They
/// see where a webhook posts, never what it posted.</summary>
public sealed class WebhookAdministration(
    Changes changes, IDbContextFactory<NexusDbContext> contexts, Webhooks webhooks, Secrets secrets, ConversationAccess access)
{
    public const int PageSize = Webhooks.PageSize;

    /// <summary>Webhooks that are not removed, of all channels, oldest first; to continue,
    /// <paramref name="after"/> is the ID of the last one so far.</summary>
    public async Task<(IReadOnlyList<WebhookInfo> Webhooks, bool More)> ListAllAsync(Guid? after, CancellationToken cancellationToken, Guid? only = null)
    {
        string current = secrets.CurrentKeyId;
        NexusDbContext database = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (database.ConfigureAwait(false))
        {
            IQueryable<ChannelWebhook> rows = database.ChannelWebhooks.Where(row => row.RemovedAt == null);
            if (after is { } from)
            {
                rows = rows.Where(row => row.Id.CompareTo(from) > 0);
            }

            if (only is { } id)
            {
                rows = rows.Where(row => row.Id == id);
            }

            IQueryable<WebhookInfo> all =
                from webhook in rows
                join channel in database.Conversations on webhook.ConversationId equals channel.Id
                join user in database.Users.IgnoreQueryFilters() on webhook.CreatedBy equals user.Id into users
                from creator in users.DefaultIfEmpty()
                orderby webhook.Id
                select new WebhookInfo(
                    webhook.Id, channel.Id, channel.Name!, webhook.Name, webhook.CreatedBy, creator == null ? null : creator.LoginName,
                    webhook.CreatedAt, webhook.LastUsedAt, webhook.TokenKey != current);
            List<WebhookInfo> page = await all.Take(PageSize + 1).ToListAsync(cancellationToken).ConfigureAwait(false);
            return page.Count > PageSize ? (page[..PageSize], true) : (page, false);
        }
    }

    /// <summary>An administrator makes a webhook for a channel, unless webhooks are off.</summary>
    /// <returns><see cref="ConversationOutcome.NotFound"/> without such a channel.</returns>
    public async Task<(ConversationOutcome Outcome, Guid Id, string? Token)> CreateAsync(
        Actor actor, Guid channelId, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (webhooks.Managers == WebhookManagers.Off)
        {
            return (ConversationOutcome.WebhooksOff, Guid.Empty, null);
        }

        (ChannelWebhook, string)? made = null;
        ConversationOutcome outcome = await changes.RunAsync([], async change =>
        {
            if (await ConversationAccess.LockAsync(change, channelId).ConfigureAwait(false) is not { Kind: ConversationKind.Channel } channel)
            {
                return ConversationOutcome.NotFound;
            }

            if (Webhooks.Refusal(channel) is { } refused)
            {
                return refused;
            }

            (ConversationOutcome added, made) = await webhooks.AddAsync(change, channelId, name, createdBy: null).ConfigureAwait(false);
            if (added == ConversationOutcome.Done)
            {
                await change.RecordAsync(actor, AuditAction.CreateWebhook, subject: made!.Value.Item1.Id).ConfigureAwait(false);
            }

            return added;
        }, cancellationToken).ConfigureAwait(false);
        return outcome == ConversationOutcome.Done && made is var (webhook, token)
            ? (ConversationOutcome.Done, webhook.Id, token)
            : (outcome, Guid.Empty, null);
    }

    /// <summary>An administrator removes any webhook. Removing it again changes nothing.</summary>
    /// <returns><c>false</c> if there is no such webhook.</returns>
    public Task<bool> RemoveAsync(Actor actor, Guid webhookId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return changes.RunAsync([], async change =>
        {
            ChannelWebhook? webhook = await change.Database.ChannelWebhooks.AsTracking()
                .FirstOrDefaultAsync(row => row.Id == webhookId, CancellationToken.None).ConfigureAwait(false);
            if (webhook is null)
            {
                return false;
            }

            if (await webhooks.RemoveAsync(change, webhook).ConfigureAwait(false))
            {
                await change.RecordAsync(actor, AuditAction.RemoveWebhook, subject: webhook.Id).ConfigureAwait(false);
            }

            return true;
        }, cancellationToken);
    }

    /// <summary>An administrator renames any webhook that is not removed, unless webhooks are off; its messages show the new
    /// name.</summary>
    public async Task<ConversationOutcome> RenameAsync(Actor actor, Guid webhookId, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (webhooks.Managers == WebhookManagers.Off)
        {
            return ConversationOutcome.WebhooksOff;
        }

        Guid? channel = await ChannelOfAsync(webhookId, cancellationToken).ConfigureAwait(false);
        ConversationOutcome outcome = ConversationOutcome.WebhookNotFound;
        if (channel is { } id)
        {
            await access.AsSystemAsync(id, async scope =>
            {
                ChannelWebhook? webhook = await scope.Database.ChannelWebhooks.AsTracking()
                    .FirstOrDefaultAsync(row => row.Id == webhookId && row.RemovedAt == null, CancellationToken.None).ConfigureAwait(false);
                if (webhook is null)
                {
                    return;
                }

                if (await Webhooks.RenameAsync(scope, webhook, name).ConfigureAwait(false))
                {
                    await scope.Change.RecordAsync(actor, AuditAction.RenameWebhook, subject: webhook.Id).ConfigureAwait(false);
                }

                outcome = ConversationOutcome.Done;
            }, cancellationToken).ConfigureAwait(false);
        }

        return outcome;
    }

    /// <summary>An administrator replaces the address of any webhook that is not removed, unless webhooks are off: the old one
    /// stops at once.</summary>
    /// <returns>The new token, or <c>null</c> with the reason.</returns>
    public async Task<(ConversationOutcome Outcome, string? Token)> ReplaceAddressAsync(Actor actor, Guid webhookId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (webhooks.Managers == WebhookManagers.Off)
        {
            return (ConversationOutcome.WebhooksOff, null);
        }

        string? token = await changes.RunAsync([], async change =>
        {
            ChannelWebhook? webhook = await change.Database.ChannelWebhooks.AsTracking()
                .FirstOrDefaultAsync(row => row.Id == webhookId && row.RemovedAt == null, CancellationToken.None).ConfigureAwait(false);
            if (webhook is null)
            {
                return null;
            }

            string made = webhooks.Replace(webhook);
            await change.RecordAsync(actor, AuditAction.ReplaceWebhookAddress, subject: webhook.Id).ConfigureAwait(false);
            return made;
        }, cancellationToken).ConfigureAwait(false);
        return token is null ? (ConversationOutcome.WebhookNotFound, null) : (ConversationOutcome.Done, token);
    }

    private async Task<Guid?> ChannelOfAsync(Guid webhookId, CancellationToken cancellationToken)
    {
        NexusDbContext database = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (database.ConfigureAwait(false))
        {
            return await database.ChannelWebhooks.Where(row => row.Id == webhookId && row.RemovedAt == null)
                .Select(row => (Guid?)row.ConversationId).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        }
    }

}
