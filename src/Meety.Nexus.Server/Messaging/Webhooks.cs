using System.Threading.RateLimiting;
using Meety.Nexus.Server.Accounts;
using Meety.Nexus.Server.Diagnostics;
using Meety.Nexus.Server.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Meety.Nexus.Server.Messaging;

/// <summary>A webhook as members of its channel see it, never its address. <c>CreatedBy</c> is the owner who made it;
/// <c>null</c> if an administrator did or the account is deleted.</summary>
public sealed record WebhookView(
    Guid Id, string Name, Person? CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset? LastUsedAt, string? Picture = null);

/// <summary>What a program sends to the address of a webhook, cleaned.</summary>
/// <param name="Text">Result of <see cref="MessageContent.CleanText"/>.</param>
/// <param name="ThreadId">A message of the channel to reply to.</param>
/// <param name="RequestId">Repeating it returns the first message.</param>
public sealed record WebhookPost(string Text, Guid? ThreadId, Guid RequestId);

/// <summary>Incoming webhooks: addresses of channels to which other programs post messages. Owners of a channel make and
/// remove them, administrators too; the address carries a signed secret (<see cref="SecretPurpose.Webhook"/>), shown once.
/// Their messages have no author but the webhook (<see cref="AppView"/>); a removed webhook keeps its name.</summary>
public sealed partial class Webhooks(
    ConversationAccess access, Secrets secrets, LinkPreviews links, IOptions<MessagingOptions> options, ILogger<Webhooks> logger) : IDisposable
{
    public const int PageSize = 50;

    /// <summary><see cref="ChannelWebhook.LastUsedAt"/> is written at most this often.</summary>
    private static readonly TimeSpan UseResolution = TimeSpan.FromMinutes(1);

    private readonly PartitionedRateLimiter<Guid> _posts = PartitionedRateLimiter.Create<Guid, Guid>(webhook =>
        RateLimitPartition.GetFixedWindowLimiter(webhook, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = options.Value.Channels.WebhookMessagesPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));

    internal WebhookManagers Managers => options.Value.Channels.Webhooks;

    /// <summary>One line of visible characters, as names of groups, up to <see cref="ChannelWebhook.MaxNameLength"/>.</summary>
    public static string? CleanName(string? name) => Names.Clean(name?.Trim(), ChannelWebhook.MaxNameLength);

    /// <summary>Whether owners of channels make webhooks, by the setting.</summary>
    public bool OwnersCreate => Managers == WebhookManagers.Owners;

    /// <summary>The webhooks of a channel that are not removed, oldest first, for its members.</summary>
    /// <returns><see cref="ConversationOutcome.NotFound"/> if the own user is not a member.</returns>
    public Task<(ConversationOutcome Outcome, IReadOnlyList<WebhookView> Webhooks)> ListAsync(
        SignedInDevice device, Guid id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        Guid me = device.User.Id;
        return access.ReadAsync<(ConversationOutcome, IReadOnlyList<WebhookView>)>(async database =>
        {
            var conversation = await database.Conversations.Where(row => row.Id == id
                    && database.ConversationMembers.Any(member => member.ConversationId == id && member.UserId == me))
                .Select(row => new { row.Kind }).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (conversation is null)
            {
                return (ConversationOutcome.NotFound, []);
            }

            if (conversation.Kind != ConversationKind.Channel)
            {
                return (ConversationOutcome.NotAChannel, []);
            }

            List<WebhookView> found = await (
                from webhook in database.ChannelWebhooks.Where(row => row.ConversationId == id && row.RemovedAt == null)
                join user in database.Users.IgnoreQueryFilters() on webhook.CreatedBy equals user.Id into users
                from creator in users.DefaultIfEmpty()
                orderby webhook.CreatedAt, webhook.Id
                select new WebhookView(
                    webhook.Id, webhook.Name,
                    creator == null ? null : new Person(creator.Id, creator.LoginName, creator.DisplayName, creator.Picture, creator.RemovedAt != null),
                    webhook.CreatedAt, webhook.LastUsedAt, webhook.PictureVersion))
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return (ConversationOutcome.Done, found);
        }, cancellationToken);
    }

    /// <summary>An owner makes a webhook for the channel. The token of its address is in the answer and nowhere else. The
    /// name is cleaned, at most <see cref="ChannelWebhook.MaxNameLength"/> characters.</summary>
    public async Task<(ConversationOutcome Outcome, WebhookView? Webhook, string? Token)> CreateAsync(
        SignedInDevice device, Guid id, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (Managers != WebhookManagers.Owners)
        {
            return (Managers == WebhookManagers.Off ? ConversationOutcome.WebhooksOff : ConversationOutcome.WebhooksByAdministrators, null, null);
        }

        Guid me = device.User.Id;
        (ChannelWebhook, string)? made = null;
        ConversationOutcome outcome = await access.AsMemberAsync(device, id, [], async scope =>
        {
            if (Refusal(scope.Conversation) is { } refused)
            {
                return refused;
            }

            if (scope.Me.Role != MemberRole.Owner)
            {
                return ConversationOutcome.OwnersOnly;
            }

            (ConversationOutcome added, made) = await AddAsync(scope.Change, id, name, me).ConfigureAwait(false);
            if (added == ConversationOutcome.Done)
            {
                scope.Change.Record(Audit(scope.Change, AuditAction.CreateWebhook, made!.Value.Item1.Id, user: me));
            }

            return added;
        }, cancellationToken).ConfigureAwait(false);
        return outcome == ConversationOutcome.Done && made is var (webhook, token)
            ? (ConversationOutcome.Done, new WebhookView(webhook.Id, webhook.Name, device.User, webhook.CreatedAt, null), token)
            : (outcome, null, null);
    }

    /// <summary>An owner removes a webhook of the channel, whatever the setting: its address stops working at once.
    /// Removing it again changes nothing.</summary>
    public Task<ConversationOutcome> RemoveAsync(SignedInDevice device, Guid id, Guid webhookId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        Guid me = device.User.Id;
        return access.AsMemberAsync(device, id, [], async scope =>
        {
            if (scope.Conversation.Kind != ConversationKind.Channel)
            {
                return ConversationOutcome.NotAChannel;
            }

            if (scope.Me.Role != MemberRole.Owner)
            {
                return ConversationOutcome.OwnersOnly;
            }

            ChannelWebhook? webhook = await scope.Database.ChannelWebhooks.AsTracking()
                .FirstOrDefaultAsync(row => row.Id == webhookId && row.ConversationId == id, CancellationToken.None).ConfigureAwait(false);
            if (webhook is null)
            {
                return ConversationOutcome.WebhookNotFound;
            }

            if (await RemoveAsync(scope.Change, webhook).ConfigureAwait(false))
            {
                scope.Change.Record(Audit(scope.Change, AuditAction.RemoveWebhook, webhook.Id, user: me));
            }

            return ConversationOutcome.Done;
        }, cancellationToken);
    }

    /// <summary>An owner renames a webhook of the channel; its messages show the new name.</summary>
    public Task<ConversationOutcome> RenameAsync(SignedInDevice device, Guid id, Guid webhookId, string name, CancellationToken cancellationToken) =>
        AsOwnerAsync(device, id, webhookId, async (scope, webhook) =>
        {
            if (await RenameAsync(scope, webhook, name).ConfigureAwait(false))
            {
                scope.Change.Record(Audit(scope.Change, AuditAction.RenameWebhook, webhook.Id, user: scope.Me.UserId));
            }

            return ConversationOutcome.Done;
        }, cancellationToken);

    /// <summary>An owner replaces the address of a webhook: the new token is in the answer and nowhere else, the old one stops
    /// at once. The webhook keeps its ID, name, picture and messages.</summary>
    public async Task<(ConversationOutcome Outcome, string? Token)> ReplaceAddressAsync(
        SignedInDevice device, Guid id, Guid webhookId, CancellationToken cancellationToken)
    {
        string? token = null;
        ConversationOutcome outcome = await AsOwnerAsync(device, id, webhookId, (scope, webhook) =>
        {
            token = Replace(webhook);
            scope.Change.Record(Audit(scope.Change, AuditAction.ReplaceWebhookAddress, webhook.Id, user: scope.Me.UserId));
            return Task.FromResult(ConversationOutcome.Done);
        }, cancellationToken).ConfigureAwait(false);
        return (outcome, outcome == ConversationOutcome.Done ? token : null);
    }

    /// <summary>An owner sets the picture of a webhook: a file accepted as people's pictures (<see cref="PictureService.Accepted"/>).</summary>
    /// <returns>The version; <see cref="ConversationOutcome.InvalidPicture"/> for a file that is not accepted.</returns>
    public async Task<(ConversationOutcome Outcome, string? Version)> SetPictureAsync(
        SignedInDevice device, Guid id, Guid webhookId, byte[] file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (PictureService.Accepted(file) is not { } type)
        {
            return (ConversationOutcome.InvalidPicture, null);
        }

        string version = PictureService.VersionOf(file);
        ConversationOutcome outcome = await AsOwnerAsync(device, id, webhookId, async (scope, webhook) =>
        {
            if (await scope.Database.WebhookPictures.AsTracking().SingleOrDefaultAsync(row => row.WebhookId == webhook.Id, CancellationToken.None)
                .ConfigureAwait(false) is { } present)
            {
                (present.Type, present.Content) = (type, file);
            }
            else
            {
                scope.Database.WebhookPictures.Add(new WebhookPicture { WebhookId = webhook.Id, Type = type, Content = file });
            }

            if (webhook.PictureVersion != version)
            {
                webhook.PictureVersion = version;
                await RetellAsync(scope, webhook).ConfigureAwait(false);
            }

            return ConversationOutcome.Done;
        }, cancellationToken).ConfigureAwait(false);
        return (outcome, outcome == ConversationOutcome.Done ? version : null);
    }

    /// <summary>An owner removes the picture of a webhook; its messages show letters again. Repeating it changes nothing.</summary>
    public Task<ConversationOutcome> RemovePictureAsync(SignedInDevice device, Guid id, Guid webhookId, CancellationToken cancellationToken) =>
        AsOwnerAsync(device, id, webhookId, async (scope, webhook) =>
        {
            if (webhook.PictureVersion is not null)
            {
                await DropPictureAsync(scope.Change, webhook).ConfigureAwait(false);
                await RetellAsync(scope, webhook).ConfigureAwait(false);
            }

            return ConversationOutcome.Done;
        }, cancellationToken);

    /// <summary>The picture of a webhook of a channel, for its members, by version (it never changes for one).</summary>
    public Task<PictureFile?> FindPictureAsync(SignedInDevice device, Guid id, Guid webhookId, string version, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        Guid me = device.User.Id;
        return access.ReadAsync(database => (
                from webhook in database.ChannelWebhooks
                where webhook.Id == webhookId && webhook.ConversationId == id && webhook.PictureVersion == version
                    && database.ConversationMembers.Any(member => member.ConversationId == id && member.UserId == me)
                join picture in database.WebhookPictures on webhook.Id equals picture.WebhookId
                select new PictureFile(picture.Type, picture.Content))
            .FirstOrDefaultAsync(cancellationToken), cancellationToken);
    }

    /// <summary>Renames the webhook in the locked channel and tells its members.</summary>
    /// <returns>Whether the name changed.</returns>
    internal static async Task<bool> RenameAsync(ConversationScope scope, ChannelWebhook webhook, string name)
    {
        if (webhook.Name == name)
        {
            return false;
        }

        webhook.Name = name;
        await RetellAsync(scope, webhook).ConfigureAwait(false);
        return true;
    }

    /// <summary>A new token for the webhook; the old one stops at once (only the new hash is kept).</summary>
    internal string Replace(ChannelWebhook webhook)
    {
        string token = secrets.NewToken(SecretPurpose.Webhook);
        webhook.TokenHash = Secrets.HashOfIssued(token);
        webhook.TokenKey = secrets.CurrentKeyId;
        AddressReplaced(logger);
        return token;
    }

    /// <summary>Its messages show its name and picture: they are changed in the next version, so clients read them again.</summary>
    private static async Task RetellAsync(ConversationScope scope, ChannelWebhook webhook)
    {
        long version = scope.Advance();
        await scope.Database.Messages.Where(row => row.WebhookId == webhook.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.ChangedIn, version), CancellationToken.None).ConfigureAwait(false);
    }

    private static async Task DropPictureAsync(Change change, ChannelWebhook webhook)
    {
        webhook.PictureVersion = null;
        await change.Database.WebhookPictures.Where(row => row.WebhookId == webhook.Id).ExecuteDeleteAsync(CancellationToken.None)
            .ConfigureAwait(false);
    }

    /// <summary>Work of an owner on a webhook of the channel that is not removed, where owners manage webhooks.</summary>
    private Task<ConversationOutcome> AsOwnerAsync(
        SignedInDevice device, Guid id, Guid webhookId, Func<MemberScope, ChannelWebhook, Task<ConversationOutcome>> work,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (Managers != WebhookManagers.Owners)
        {
            return Task.FromResult(Managers == WebhookManagers.Off ? ConversationOutcome.WebhooksOff : ConversationOutcome.WebhooksByAdministrators);
        }

        return access.AsMemberAsync(device, id, [], async scope =>
        {
            if (Refusal(scope.Conversation) is { } refused)
            {
                return refused;
            }

            if (scope.Me.Role != MemberRole.Owner)
            {
                return ConversationOutcome.OwnersOnly;
            }

            ChannelWebhook? webhook = await scope.Database.ChannelWebhooks.AsTracking()
                .FirstOrDefaultAsync(row => row.Id == webhookId && row.ConversationId == id && row.RemovedAt == null, CancellationToken.None)
                .ConfigureAwait(false);
            return webhook is null ? ConversationOutcome.WebhookNotFound : await work(scope, webhook).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>A program posts a message with the token of a webhook's address. A forged or mistyped token is refused before
    /// the database. The message goes to the members as every message does: events, mentions, notifications.</summary>
    /// <returns><see cref="ConversationOutcome.WebhookNotFound"/> for an unknown, removed or forged token alike; the
    /// message's ID and sequence when done, also for a repeated request.</returns>
    public async Task<(ConversationOutcome Outcome, Guid Id, long Sequence)> PostAsync(
        string? token, WebhookPost post, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(post);
        if (secrets.CheckToken(SecretPurpose.Webhook, token) is not { } check)
        {
            return (ConversationOutcome.WebhookNotFound, Guid.Empty, 0);
        }

        if (Managers == WebhookManagers.Off)
        {
            return (ConversationOutcome.WebhooksOff, Guid.Empty, 0);
        }

        // Tokens are not re-signed with a newer key: one of an older key is known by its own hash. Replacing an address makes a
        // new token, and the old hash is gone.
        byte[] hash = check.Former ?? check.Hash;
        var known = await access.ReadAsync(database => database.ChannelWebhooks.Where(row => row.TokenHash == hash)
            .Select(row => new { row.Id, row.ConversationId }).FirstOrDefaultAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        if (known is null)
        {
            return (ConversationOutcome.WebhookNotFound, Guid.Empty, 0);
        }

        using RateLimitLease lease = _posts.AttemptAcquire(known.Id);
        if (!lease.IsAcquired)
        {
            return (ConversationOutcome.WebhookBusy, Guid.Empty, 0);
        }

        (Guid Id, long Sequence) result = default;
        bool repeated = false;
        ConversationOutcome outcome = ConversationOutcome.WebhookNotFound;
        await access.AsSystemAsync(known.ConversationId, async scope =>
        {
            ChannelWebhook? webhook = await scope.Database.ChannelWebhooks.AsTracking()
                .FirstOrDefaultAsync(row => row.Id == known.Id && row.TokenHash == hash, CancellationToken.None).ConfigureAwait(false);
            if (webhook is null)
            {
                return; // Removed meanwhile.
            }

            (outcome, result, repeated) = await WriteAsync(scope, webhook, post).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        if (outcome == ConversationOutcome.Done && !repeated)
        {
            Metrics.WebhookMessages.Add(1);
            Metrics.MessagesSent.Add(1);
        }
        else if (outcome != ConversationOutcome.Done)
        {
            Refused(logger, outcome);
        }

        return (outcome, result.Id, result.Sequence);
    }

    public void Dispose() => _posts.Dispose();

    private async Task<(ConversationOutcome Outcome, (Guid Id, long Sequence) Message, bool Repeated)> WriteAsync(
        ConversationScope scope, ChannelWebhook webhook, WebhookPost post)
    {
        Guid channelId = scope.Conversation.Id;
        byte[] fingerprint = ConversationMessages.Fingerprint(channelId, post.ThreadId, post.Text, []);
        var earlier = await scope.Database.Messages.Where(row => row.WebhookId == webhook.Id && row.RequestId == post.RequestId)
            .Select(row => new { row.Id, row.Sequence, row.RequestHash }).FirstOrDefaultAsync(CancellationToken.None).ConfigureAwait(false);
        if (earlier is not null)
        {
            return earlier.RequestHash is { } sent && sent.AsSpan().SequenceEqual(fingerprint)
                ? (ConversationOutcome.Done, (earlier.Id, earlier.Sequence), true)
                : (ConversationOutcome.RequestIdReused, default, false);
        }

        if (scope.Conversation.ArchivedAt is not null)
        {
            return (ConversationOutcome.Archived, default, false);
        }

        Message? root = null;
        if (post.ThreadId is { } rootId)
        {
            // Every message of the channel, as a member who sees all would: the webhook has no history floor.
            root = await scope.Database.Messages.AsTracking()
                .FirstOrDefaultAsync(row => row.Id == rootId && row.ConversationId == channelId && row.DeletedAt == null, CancellationToken.None)
                .ConfigureAwait(false);
            if (root is null)
            {
                return (ConversationOutcome.MessageNotFound, default, false);
            }

            if (root.ThreadId is not null)
            {
                return (ConversationOutcome.NestedThread, default, false);
            }
        }

        Conversation channel = scope.Conversation;
        channel.LastSequence++;
        long version = scope.Advance();
        if (root is null)
        {
            channel.ActiveAt = scope.Change.Now;
        }
        else
        {
            root.Replies++;
            root.LastReplyAt = scope.Change.Now;
            root.ChangedIn = version;
        }

        Message message = new()
        {
            Id = Guid.CreateVersion7(),
            ConversationId = channelId,
            Sequence = channel.LastSequence,
            WebhookId = webhook.Id,
            RequestId = post.RequestId,
            RequestHash = fingerprint,
            Kind = MessageKind.Text,
            Text = post.Text,
            CreatedAt = scope.Change.Now,
            ChangedIn = version,
            ThreadId = post.ThreadId,
        };
        scope.Database.Messages.Add(message);
        await Mentions.WriteAsync(scope, message).ConfigureAwait(false);
        await links.WriteAsync(scope, message).ConfigureAwait(false);
        if (webhook.LastUsedAt is not { } used || scope.Change.Now - used >= UseResolution)
        {
            webhook.LastUsedAt = scope.Change.Now;
        }

        return (ConversationOutcome.Done, (message.Id, message.Sequence), false);
    }

    /// <summary>Why no webhook can be made for this conversation now.</summary>
    internal static ConversationOutcome? Refusal(Conversation conversation) => conversation switch
    {
        { Kind: not ConversationKind.Channel } => ConversationOutcome.NotAChannel,
        { ArchivedAt: not null } => ConversationOutcome.Archived,
        _ => null,
    };

    /// <summary>A new webhook in the locked channel, unless it has as many as it can have.</summary>
    internal async Task<(ConversationOutcome Outcome, (ChannelWebhook Webhook, string Token)? Made)> AddAsync(
        Change change, Guid channelId, string name, Guid? createdBy)
    {
        int existing = await change.Database.ChannelWebhooks.CountAsync(row => row.ConversationId == channelId && row.RemovedAt == null, CancellationToken.None)
            .ConfigureAwait(false);
        if (existing >= ChannelWebhook.MaxPerChannel)
        {
            return (ConversationOutcome.TooManyWebhooks, null);
        }

        string token = secrets.NewToken(SecretPurpose.Webhook);
        ChannelWebhook webhook = new()
        {
            Id = Guid.CreateVersion7(),
            ConversationId = channelId,
            Name = name,
            TokenHash = Secrets.HashOfIssued(token),
            TokenKey = secrets.CurrentKeyId,
            CreatedBy = createdBy,
            CreatedAt = change.Now,
        };
        change.Database.ChannelWebhooks.Add(webhook);
        Made(logger);
        return (ConversationOutcome.Done, (webhook, token));
    }

    /// <summary>Takes its secret and its picture; the row stays for its messages.</summary>
    /// <returns>Whether it was not removed before.</returns>
    internal async Task<bool> RemoveAsync(Change change, ChannelWebhook webhook)
    {
        if (webhook.RemovedAt is not null)
        {
            return false;
        }

        webhook.TokenHash = null;
        webhook.RemovedAt = change.Now;
        await DropPictureAsync(change, webhook).ConfigureAwait(false);
        Removed(logger);
        return true;
    }

    private static AuditRecord Audit(Change change, AuditAction action, Guid webhook, Guid user) =>
        new() { At = change.Now, Action = action, Succeeded = true, Local = false, UserId = user, SubjectId = webhook };

    [LoggerMessage(EventId = 2043, Level = LogLevel.Information, Message = "An incoming webhook was made")]
    private static partial void Made(ILogger logger);

    [LoggerMessage(EventId = 2044, Level = LogLevel.Information, Message = "An incoming webhook was removed")]
    private static partial void Removed(ILogger logger);

    [LoggerMessage(EventId = 2045, Level = LogLevel.Information, Message = "A webhook message was refused: {Outcome}")]
    private static partial void Refused(ILogger logger, ConversationOutcome outcome);

    [LoggerMessage(EventId = 2046, Level = LogLevel.Information, Message = "The address of an incoming webhook was replaced")]
    private static partial void AddressReplaced(ILogger logger);
}
