using Meety.Nexus.Server.Messaging;
using Meety.Nexus.Server.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Meety.Nexus.Server.Administration;

/// <summary>A channel as administrators see it: what it is and who runs it, never what is written in it.</summary>
/// <param name="Id">The ID of its conversation.</param>
/// <param name="Name">Unique in the installation, any case.</param>
/// <param name="Visibility">Public channels are found by every user; private ones only by their members.</param>
/// <param name="Topic">One line, or <c>null</c>.</param>
/// <param name="ArchivedAt">Read-only since then; <c>null</c> while open.</param>
/// <param name="JoinsNewUsers">New users join it when their account is created.</param>
/// <param name="Members">How many.</param>
/// <param name="Owners">How many of them are owners; without one, only administrators can make somebody owner.</param>
/// <param name="CreatedAt">When it was created.</param>
/// <param name="ActiveAt">Of its newest message, or of the creation.</param>
public sealed record ChannelInfo(
    Guid Id, string Name, ChannelVisibility Visibility, string? Topic, DateTimeOffset? ArchivedAt, bool JoinsNewUsers, int Members,
    int Owners, DateTimeOffset CreatedAt, DateTimeOffset ActiveAt);

/// <summary>Only what is given changes.</summary>
/// <param name="Name">Result of <see cref="ChannelNames.Clean"/>.</param>
/// <param name="Topic">Result of <see cref="ChannelNames.CleanTopic"/>; empty removes it.</param>
/// <param name="JoinsNewUsers">Whether new users join it.</param>
/// <param name="Archived">Archive or restore.</param>
public sealed record ChannelChange(string? Name = null, string? Topic = null, bool? JoinsNewUsers = null, bool? Archived = null);

public enum ChannelAdministrationOutcome
{
    Done,
    UnknownChannel,
    UnknownUser,
    NameTaken,
    TooManyMembers,
}

/// <summary>What administrators do with channels. They see names, members and activity, never messages; every change is
/// audited and reaches the members as their own changes do.</summary>
public sealed class ChannelAdministration(
    Changes changes, IDbContextFactory<NexusDbContext> contexts, IOptions<MessagingOptions> messaging)
{
    public const int PageSize = 50;

    /// <summary>Channels whose name contains <paramref name="text"/> (any case; <c>null</c> for all), by name; to continue,
    /// <paramref name="after"/> is the name key and ID of the last one so far.</summary>
    /// <returns>By name, and whether there are more.</returns>
    public async Task<(IReadOnlyList<ChannelInfo> Channels, bool More)> ListAsync(
        string? text, (string NameKey, Guid Id)? after, CancellationToken cancellationToken)
    {
        string part = ChannelNames.Key((text ?? string.Empty).Trim().TrimStart('#'));
        NexusDbContext database = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (database.ConfigureAwait(false))
        {
            IQueryable<Conversation> found = database.Conversations.Where(conversation => conversation.Kind == ConversationKind.Channel);
            if (part.Length > 0)
            {
                found = found.Where(conversation => conversation.NameKey!.Contains(part));
            }

            if (after is { } from)
            {
                found = found.Where(conversation => string.Compare(conversation.NameKey, from.NameKey) > 0
                    || (conversation.NameKey == from.NameKey && conversation.Id.CompareTo(from.Id) > 0));
            }

            List<ChannelInfo> page = await Info(database, found.OrderBy(conversation => conversation.NameKey).ThenBy(conversation => conversation.Id))
                .Take(PageSize + 1).ToListAsync(cancellationToken).ConfigureAwait(false);
            return page.Count > PageSize ? (page[..PageSize], true) : (page, false);
        }
    }

    public async Task<ChannelInfo?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        NexusDbContext database = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (database.ConfigureAwait(false))
        {
            return await Info(database, database.Conversations.Where(conversation => conversation.Id == id && conversation.Kind == ConversationKind.Channel))
                .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>A new channel with <paramref name="owner"/> as its owner, whatever the setting for users. The name comes from
    /// <see cref="ChannelNames.Clean"/>, the topic from <see cref="ChannelNames.CleanTopic"/>.</summary>
    public Task<(ChannelAdministrationOutcome Outcome, Guid Id)> CreateAsync(
        Actor actor, string name, ChannelVisibility visibility, string topic, Guid owner, bool joinsNewUsers, CancellationToken cancellationToken) =>
        UnlessTakenAsync(() => changes.RunAsync([owner], async change =>
        {
            if (!await Conversations.FindableAsync(change.Database, [owner]).ConfigureAwait(false))
            {
                return (ChannelAdministrationOutcome.UnknownUser, Guid.Empty);
            }

            Guid id = Conversations.Create(change, Channels.New(change, name, visibility, topic, history: null, joinsNewUsers), [(owner, MemberRole.Owner)]);
            await change.Database.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false); // The name is checked here.
            await change.RecordAsync(actor, AuditAction.CreateChannel, owner, id).ConfigureAwait(false);
            return (ChannelAdministrationOutcome.Done, id);
        }, cancellationToken), taken => (taken, Guid.Empty));

    public Task<ChannelAdministrationOutcome> ChangeAsync(Actor actor, Guid id, ChannelChange wanted, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        return UnlessTakenAsync(() => AsChannelAsync([], id, async scope =>
        {
            Conversation channel = scope.Conversation;
            bool changed = false;
            if (wanted.Name is { } name && name != channel.Name)
            {
                (channel.Name, channel.NameKey, changed) = (name, ChannelNames.Key(name), true);
            }

            if (wanted.Topic is { } topic && (topic.Length == 0 ? null : topic) != channel.Topic)
            {
                (channel.Topic, changed) = (topic.Length == 0 ? null : topic, true);
            }

            if (wanted.JoinsNewUsers is { } joins && joins != channel.JoinsNewUsers)
            {
                (channel.JoinsNewUsers, changed) = (joins, true);
            }

            if (changed)
            {
                scope.Advance();
                await scope.Database.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false); // The name is checked here.
                await scope.Change.RecordAsync(actor, AuditAction.ChangeChannel, subject: id).ConfigureAwait(false);
            }

            if (wanted.Archived is { } archived && archived != (channel.ArchivedAt is not null))
            {
                await Channels.ArchiveAsync(scope, archived).ConfigureAwait(false);
                await scope.Change.RecordAsync(actor, archived ? AuditAction.ArchiveChannel : AuditAction.RestoreChannel, subject: id).ConfigureAwait(false);
            }

            return ChannelAdministrationOutcome.Done;
        }, cancellationToken), taken => taken);
    }

    /// <summary>Makes <paramref name="user"/> an owner, adding them first if they are not a member, for example when the
    /// last owner has gone. A new member sees what the history rule allows.</summary>
    public Task<ChannelAdministrationOutcome> MakeOwnerAsync(Actor actor, Guid id, Guid user, CancellationToken cancellationToken) =>
        AsChannelAsync([user], id, async scope =>
        {
            if (!await Conversations.FindableAsync(scope.Database, [user]).ConfigureAwait(false))
            {
                return ChannelAdministrationOutcome.UnknownUser;
            }

            ConversationMember? member = await scope.Database.ConversationMembers.AsTracking()
                .SingleOrDefaultAsync(row => row.ConversationId == id && row.UserId == user, CancellationToken.None).ConfigureAwait(false);
            if (member is { Role: MemberRole.Owner })
            {
                return ChannelAdministrationOutcome.Done;
            }

            ConversationScope told = scope;
            if (member is null)
            {
                if (scope.Members.Count + 1 > messaging.Value.MaxMembers)
                {
                    return ChannelAdministrationOutcome.TooManyMembers;
                }

                scope.Database.ConversationMembers.Add(Conversations.Membership(
                    scope.Conversation, user, MemberRole.Owner, scope.Change.Now, Channels.VisibleAfter(scope.Conversation)));
                told = scope with { Members = [.. scope.Members, user] };
            }
            else
            {
                member.Role = MemberRole.Owner;
            }

            told.Advance();
            await scope.Change.RecordAsync(actor, AuditAction.MakeChannelOwner, user, id).ConfigureAwait(false);
            return ChannelAdministrationOutcome.Done;
        }, cancellationToken);

    /// <summary>Deletes the channel for everybody, with its messages, threads, reactions and files. Needs a confirmation.</summary>
    public Task<ChannelAdministrationOutcome> DeleteAsync(Actor actor, Guid id, CancellationToken cancellationToken) =>
        AsChannelAsync([], id, async scope =>
        {
            scope.Change.RequireLocked([.. scope.Members]); // Their memberships go too; the change begins again with them locked.
            await scope.Change.RecordAsync(actor, AuditAction.DeleteChannel, subject: id, count: scope.Members.Count, dangerous: true).ConfigureAwait(false);
            await HuddleEnding.CloseAsync(scope, entry: false).ConfigureAwait(false);
            await scope.Database.Conversations.Where(row => row.Id == id).ExecuteDeleteAsync(CancellationToken.None).ConfigureAwait(false);
            scope.Change.TellAboutConversation(id, scope.Members);
            return ChannelAdministrationOutcome.Done;
        }, cancellationToken);

    /// <summary>With <paramref name="users"/> locked, then the channel, as every change of a conversation.</summary>
    private Task<ChannelAdministrationOutcome> AsChannelAsync(
        Guid[] users, Guid id, Func<ConversationScope, Task<ChannelAdministrationOutcome>> work, CancellationToken cancellationToken) =>
        changes.RunAsync(users, async change =>
        {
            if (await ConversationAccess.LockAsync(change, id).ConfigureAwait(false) is not { Kind: ConversationKind.Channel } channel)
            {
                return ChannelAdministrationOutcome.UnknownChannel;
            }

            List<Guid> members = await change.Database.ConversationMembers.Where(row => row.ConversationId == id).Select(row => row.UserId)
                .ToListAsync(CancellationToken.None).ConfigureAwait(false);
            return await work(new ConversationScope(change, channel, members)).ConfigureAwait(false);
        }, cancellationToken);

    private static async Task<T> UnlessTakenAsync<T>(Func<Task<T>> work, Func<ChannelAdministrationOutcome, T> taken)
    {
        try
        {
            return await work().ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (Conversations.IsUnique(exception))
        {
            return taken(ChannelAdministrationOutcome.NameTaken);
        }
    }

    private static IQueryable<ChannelInfo> Info(NexusDbContext database, IQueryable<Conversation> channels) =>
        channels.Select(channel => new ChannelInfo(
            channel.Id, channel.Name!, channel.Visibility!.Value, channel.Topic, channel.ArchivedAt, channel.JoinsNewUsers,
            database.ConversationMembers.Count(member => member.ConversationId == channel.Id),
            database.ConversationMembers.Count(member => member.ConversationId == channel.Id && member.Role == MemberRole.Owner),
            channel.CreatedAt, channel.ActiveAt));
}
