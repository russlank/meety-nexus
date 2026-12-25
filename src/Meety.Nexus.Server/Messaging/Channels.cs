using Meety.Nexus.Server.Accounts;
using Meety.Nexus.Server.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Meety.Nexus.Server.Messaging;

/// <summary>Channels: named, lasting conversations. Public ones are found and joined by every user; private ones exist only
/// for their members, as groups do. Messages, threads, members and roles work as in every conversation
/// (<see cref="Conversations"/>, <see cref="ConversationMessages"/>); this is what only channels have.</summary>
public sealed partial class Channels(
    Changes changes, ConversationAccess access, IOptions<MessagingOptions> options, ILogger<Channels> logger)
{
    public const int PageSize = 50;

    /// <summary>Whether users may create channels; otherwise administrators do.</summary>
    public bool UsersCreate => options.Value.Channels.Creators == ChannelCreators.Everyone;

    /// <summary>Public channels and the own private ones whose name contains <paramref name="query"/> (any case), by name. To
    /// continue, <paramref name="after"/> is the name key and ID of the last one so far.</summary>
    public Task<IReadOnlyList<ChannelView>> FindAsync(
        SignedInDevice device, string? query, (string NameKey, Guid Id)? after, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        Guid me = device.User.Id;
        string part = ChannelNames.Key((query ?? string.Empty).Trim().TrimStart('#'));
        return access.ReadAsync<IReadOnlyList<ChannelView>>(async database =>
        {
            IQueryable<Conversation> found = database.Conversations.Where(conversation => conversation.Kind == ConversationKind.Channel
                && (conversation.Visibility == ChannelVisibility.Public
                    || database.ConversationMembers.Any(member => member.ConversationId == conversation.Id && member.UserId == me)));
            if (part.Length > 0)
            {
                found = found.Where(conversation => conversation.NameKey!.Contains(part));
            }

            if (after is { } from)
            {
                found = found.Where(conversation => string.Compare(conversation.NameKey, from.NameKey) > 0
                    || (conversation.NameKey == from.NameKey && conversation.Id.CompareTo(from.Id) > 0));
            }

            var rows = await found.OrderBy(conversation => conversation.NameKey).ThenBy(conversation => conversation.Id)
                .Take(Math.Clamp(limit, 1, PageSize))
                .Select(conversation => new
                {
                    Conversation = conversation,
                    Members = database.ConversationMembers.Count(member => member.ConversationId == conversation.Id),
                    Joined = database.ConversationMembers.Any(member => member.ConversationId == conversation.Id && member.UserId == me),
                })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return [.. rows.Select(row => new ChannelView(
                row.Conversation.Id, row.Conversation.Name!, ChannelFacts.Of(row.Conversation)!, row.Members, row.Joined))];
        }, cancellationToken);
    }

    /// <summary>A new channel with the own user as its owner. Public channels show everything to whoever joins
    /// (<see cref="HistoryRule.All"/>) unless <paramref name="history"/> says otherwise; private ones what comes after. The
    /// name comes from <see cref="ChannelNames.Clean"/>, the topic from <see cref="ChannelNames.CleanTopic"/>.</summary>
    public async Task<(ConversationOutcome Outcome, Guid Id)> CreateAsync(
        SignedInDevice device, string name, ChannelVisibility visibility, string topic, HistoryRule? history, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (!UsersCreate)
        {
            return (ConversationOutcome.ChannelsByAdministrators, Guid.Empty);
        }

        Guid me = device.User.Id;
        try
        {
            Guid id = await changes.RunAsync([me], async change =>
            {
                await change.RequireSignedInAsync(device).ConfigureAwait(false);
                Guid created = Conversations.Create(change, New(change, name, visibility, topic, history), [(me, MemberRole.Owner)]);
                await change.Database.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false); // The name is checked here.
                return created;
            }, cancellationToken).ConfigureAwait(false);
            Created(logger, visibility);
            return (ConversationOutcome.Done, id);
        }
        catch (DbUpdateException exception) when (Conversations.IsUnique(exception))
        {
            return (ConversationOutcome.NameTaken, Guid.Empty);
        }
    }

    /// <summary>The row of a new channel, for users and administrators alike. Without <paramref name="history"/>, public
    /// channels show everything to whoever joins, private ones what comes after.</summary>
    internal static Conversation New(
        Change change, string name, ChannelVisibility visibility, string topic, HistoryRule? history, bool joinsNewUsers = false) => new()
        {
            Id = Guid.CreateVersion7(),
            Kind = ConversationKind.Channel,
            Name = name,
            NameKey = ChannelNames.Key(name),
            Visibility = visibility,
            Topic = topic.Length == 0 ? null : topic,
            History = history ?? (visibility == ChannelVisibility.Public ? HistoryRule.All : HistoryRule.Joined),
            JoinsNewUsers = joinsNewUsers,
            CreatedAt = change.Now,
            ActiveAt = change.Now,
        };

    /// <summary>The own user joins a public channel. Joining one of the own channels again changes nothing; a private channel
    /// of others is not found, as if it did not exist.</summary>
    public Task<ConversationOutcome> JoinAsync(SignedInDevice device, Guid id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        Guid me = device.User.Id;
        return access.AsUserAsync(device, id, scope =>
        {
            Conversation channel = scope.Conversation;
            if (scope.Me is not null)
            {
                return Task.FromResult(ConversationOutcome.Done);
            }

            if (channel.Kind != ConversationKind.Channel || channel.Visibility != ChannelVisibility.Public)
            {
                return Task.FromResult(ConversationOutcome.NotFound);
            }

            if (scope.Members.Count + 1 > options.Value.MaxMembers)
            {
                return Task.FromResult(ConversationOutcome.TooManyMembers);
            }

            scope.Database.ConversationMembers.Add(Conversations.Membership(channel, me, MemberRole.Member, scope.Change.Now, VisibleAfter(channel)));
            new ConversationScope(scope.Change, channel, [.. scope.Members, me]).Advance();
            return Task.FromResult(ConversationOutcome.Done);
        }, cancellationToken);
    }

    /// <summary>Owners archive a channel, which makes it read-only and keeps it findable, or restore it.</summary>
    public Task<ConversationOutcome> ArchiveAsync(SignedInDevice device, Guid id, bool archived, CancellationToken cancellationToken) =>
        access.AsMemberAsync(device, id, [], async scope =>
        {
            if (scope.Conversation.Kind != ConversationKind.Channel)
            {
                return ConversationOutcome.NotAChannel;
            }

            if (scope.Me.Role != MemberRole.Owner)
            {
                return ConversationOutcome.OwnersOnly;
            }

            await ArchiveAsync(scope, archived).ConfigureAwait(false);
            return ConversationOutcome.Done;
        }, cancellationToken);

    /// <summary>Where a new member's view begins, by the history rule.</summary>
    internal static long VisibleAfter(Conversation channel) => channel.History == HistoryRule.All ? 0 : channel.LastSequence;

    /// <summary>Archives or restores, also for an administrator. Archiving again keeps the first time. Archiving ends the
    /// channel's huddle.</summary>
    internal static async Task ArchiveAsync(ConversationScope scope, bool archived)
    {
        if (archived)
        {
            await HuddleEnding.CloseAsync(scope, entry: true).ConfigureAwait(false);
        }

        Conversation channel = scope.Conversation;
        DateTimeOffset? before = channel.ArchivedAt;
        channel.ArchivedAt = archived ? before ?? scope.Change.Now : null;
        if (channel.ArchivedAt != before)
        {
            scope.Advance();
        }
    }

    [LoggerMessage(EventId = 2024, Level = LogLevel.Information, Message = "A {Visibility} channel was created")]
    private static partial void Created(ILogger logger, ChannelVisibility visibility);
}

/// <summary>Channels that every new user joins, in the change that creates the account.</summary>
public static class DefaultChannels
{
    /// <summary>The new user joins each channel marked for new users that is not archived and has room. The channels are
    /// locked in the order of their IDs, after the users, as every change of a conversation is.</summary>
    public static async Task JoinAsync(Change change, Guid user, int maxMembers)
    {
        ArgumentNullException.ThrowIfNull(change);
        List<Guid> ids = await change.Database.Conversations
            .Where(conversation => conversation.Kind == ConversationKind.Channel && conversation.JoinsNewUsers && conversation.ArchivedAt == null)
            .OrderBy(conversation => conversation.Id).Select(conversation => conversation.Id)
            .ToListAsync(CancellationToken.None).ConfigureAwait(false);
        foreach (Guid id in ids)
        {
            Conversation? channel = await ConversationAccess.LockAsync(change, id).ConfigureAwait(false);
            if (channel is null)
            {
                continue;
            }

            List<Guid> members = await change.Database.ConversationMembers.Where(row => row.ConversationId == id).Select(row => row.UserId)
                .ToListAsync(CancellationToken.None).ConfigureAwait(false);
            if (members.Count + 1 > maxMembers || members.Contains(user))
            {
                continue;
            }

            change.Database.ConversationMembers.Add(Conversations.Membership(channel, user, MemberRole.Member, change.Now, Channels.VisibleAfter(channel)));
            new ConversationScope(change, channel, [.. members, user]).Advance();
        }
    }
}
