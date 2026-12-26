using Meety.Nexus.Server.Accounts;
using Meety.Nexus.Server.Storage;
using Microsoft.EntityFrameworkCore;

namespace Meety.Nexus.Server.Messaging;

/// <summary>The huddles that run in conversations, as their members see them: independent of the history floor, so a
/// member who cleared the history still finds it.</summary>
internal static class HuddleViews
{
    /// <summary>People named in a running huddle; the count covers all.</summary>
    public const int ListedPeople = 8;

    /// <summary>For each of these conversations that has one: its starting or running huddle.</summary>
    public static async Task<Dictionary<Guid, HuddleView>> OpenAsync(
        NexusDbContext database, Guid me, IReadOnlyCollection<Guid> conversations, CancellationToken cancellationToken)
    {
        if (conversations.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. conversations];
        var rows = await (
            from huddle in database.Huddles
            where ids.Contains(huddle.ConversationId) && (huddle.State == HuddleState.Starting || huddle.State == HuddleState.Running)
            join user in database.Users.IgnoreQueryFilters() on huddle.StartedBy equals user.Id into starters
            from starter in starters.DefaultIfEmpty()
            select new
            {
                Huddle = huddle,
                Starter = starter == null ? null : new Person(starter.Id, starter.LoginName, starter.DisplayName, starter.Picture, starter.RemovedAt != null),
                Present = database.HuddlePeople.Where(person => person.HuddleId == huddle.Id && person.Present)
                    .OrderBy(person => person.FirstSeenAt).ThenBy(person => person.UserId).Select(person => person.UserId).Take(ListedPeople).ToList(),
                Count = database.HuddlePeople.Count(person => person.HuddleId == huddle.Id && person.Present),
                Mine = database.HuddlePeople.Any(person => person.HuddleId == huddle.Id && person.UserId == me && person.Present),
            })
            .AsSplitQuery().ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.ToDictionary(
            row => row.Huddle.ConversationId,
            row => new HuddleView(
                row.Huddle.Id, row.Huddle.State, row.Starter, row.Huddle.CreatedAt,
                row.Huddle.State == HuddleState.Running ? row.Huddle.Deadline : null, row.Present, row.Count, row.Mine, row.Huddle.Guests));
    }
}

/// <summary>How a huddle ends, wherever that is decided: by Nexus, by Meety, or because its conversation is archived or
/// deleted. Runs in the change that holds the conversation's lock.</summary>
internal static class HuddleEnding
{
    /// <summary>The huddle that starts or runs in the conversation, tracked; <c>null</c> if none.</summary>
    public static Task<Huddle?> OpenAsync(NexusDbContext database, Guid conversation) =>
        database.Huddles.AsTracking()
            .FirstOrDefaultAsync(
                huddle => huddle.ConversationId == conversation && (huddle.State == HuddleState.Starting || huddle.State == HuddleState.Running),
                CancellationToken.None);

    /// <summary>Ends the conversation's huddle, if one starts or runs, before the conversation is archived or deleted.</summary>
    /// <param name="scope">With the conversation locked.</param>
    /// <param name="entry">Write the history entry: not for a conversation that goes.</param>
    /// <returns>The huddle that was ended.</returns>
    public static async Task<Huddle?> CloseAsync(ConversationScope scope, bool entry)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (await OpenAsync(scope.Database, scope.Conversation.Id).ConfigureAwait(false) is not { } huddle)
        {
            return null;
        }

        await EndAsync(scope, huddle, HuddleEndReason.Closed, entry).ConfigureAwait(false);
        return huddle;
    }

    /// <summary>Ends a huddle that starts or runs: its meeting is ended (unless Meety said that it is over), who was in it is
    /// forgotten, and a huddle that had a meeting gets its history entry. A starting one fails instead: no meeting came in
    /// time, and one that comes later is ended.</summary>
    /// <param name="scope">With the huddle's conversation locked.</param>
    /// <param name="huddle">Tracked, and not over.</param>
    /// <param name="reason">Why.</param>
    /// <param name="entry">Write the history entry.</param>
    /// <param name="endMeeting">End the meeting also when it ends as empty: guests are still in it.</param>
    public static async Task EndAsync(ConversationScope scope, Huddle huddle, HuddleEndReason reason, bool entry = true, bool endMeeting = false)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(huddle);
        NexusDbContext database = scope.Database;
        DateTimeOffset now = scope.Change.Now;
        bool running = huddle.State is HuddleState.Running;
        if (reason is not HuddleEndReason.Empty || !running || endMeeting)
        {
            database.MeetingEnds.Add(new MeetingEnd
            {
                Reference = Huddle.ReferenceOf(huddle.Id),
                Occurrence = huddle.MeetingOccurrence,
                CreatedAt = now,
                NextAttemptAt = now,
            });
        }

        huddle.State = running ? HuddleState.Ended : HuddleState.Failed;
        (huddle.EndedAt, huddle.Deadline, huddle.MeetingOccurrence, huddle.MembersGoneAt, huddle.Guests) = (now, null, null, null, 0);
        huddle.EndReason = running ? reason : null;
        huddle.Failure = running ? null : CallFailure.Unavailable;
        await database.HuddlePeople.Where(person => person.HuddleId == huddle.Id).ExecuteDeleteAsync(CancellationToken.None).ConfigureAwait(false);
        Conversation conversation = scope.Conversation;
        if (running && entry)
        {
            // A history entry: it tells nobody anything new, so it neither notifies nor counts as unread.
            conversation.LastSequence++;
            long version = scope.Advance();
            conversation.ActiveAt = now;
            database.Messages.Add(new Message
            {
                Id = Guid.CreateVersion7(),
                ConversationId = conversation.Id,
                Sequence = conversation.LastSequence,
                HuddleId = huddle.Id,
                RequestId = huddle.Id,
                Kind = MessageKind.Huddle,
                CreatedAt = now,
                ChangedIn = version,
            });
        }
        else
        {
            scope.Advance();
        }

        await database.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
    }
}
