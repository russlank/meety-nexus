using Meety.Nexus.Server.Diagnostics;
using Meety.Nexus.Server.Meetings;
using Meety.Nexus.Server.Messaging;
using Meety.Nexus.Server.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Meety.Nexus.Server.Huddles;

/// <summary>A huddle that starts or runs, with what Nexus knows of its meeting.</summary>
/// <param name="Id">Of the huddle.</param>
/// <param name="Conversation">Where it runs.</param>
/// <param name="State">Starting or running.</param>
/// <param name="Occurrence">Of its meeting, once known.</param>
/// <param name="Since">When it began to run, or was started.</param>
/// <param name="Deadline">While starting: by when the meeting has to be there; while running: the time limit, if any.</param>
/// <param name="MembersGoneAt">Since when only guests are in it.</param>
public sealed record OpenHuddle(
    Guid Id, Guid Conversation, HuddleState State, string? Occurrence, DateTimeOffset Since, DateTimeOffset? Deadline, DateTimeOffset? MembersGoneAt = null);

/// <summary>What to do after a reading of a huddle's meeting: connections of people who are no longer members, to remove. The
/// next reading lists them again if they are still there.</summary>
public sealed record HuddleReading(IReadOnlyList<string> Remove);

/// <summary>Keeps huddles in step with their meetings, as Meety's readings and notifications say: each decision under the
/// conversation's lock, from the huddle as it is then, and only under the ownership in which Meety was asked.</summary>
public sealed class HuddleMeetings(ConversationAccess access, Changes changes, IOptions<HuddleOptions> options, ILogger<HuddleMeetings> logger)
{
    /// <summary>The huddles that start or run, oldest first.</summary>
    public Task<List<OpenHuddle>> OpenAsync(CancellationToken cancellationToken) =>
        access.ReadAsync(
            database => database.Huddles.Where(huddle => huddle.State == HuddleState.Starting || huddle.State == HuddleState.Running)
                .OrderBy(huddle => huddle.CreatedAt)
                .Select(huddle => new OpenHuddle(
                    huddle.Id, huddle.ConversationId, huddle.State, huddle.MeetingOccurrence, huddle.ReadyAt ?? huddle.CreatedAt, huddle.Deadline,
                    huddle.MembersGoneAt))
                .ToListAsync(cancellationToken),
            cancellationToken);

    /// <summary>What the cleanup needs to know of the huddles of listed meetings, read without a lock.</summary>
    public Task<Dictionary<Guid, (HuddleState State, string? Occurrence)>> OfMeetingsAsync(Guid[] huddles, CancellationToken cancellationToken) =>
        access.ReadAsync(
            database => database.Huddles.Where(huddle => huddles.Contains(huddle.Id))
                .ToDictionaryAsync(huddle => huddle.Id, huddle => (huddle.State, huddle.MeetingOccurrence), cancellationToken),
            cancellationToken);

    /// <summary>A reading of a running huddle's meeting: notes its occurrence if none is known yet, who is there, how many guests,
    /// and which connections belong to people who are no longer members. Ends it at its time limit, and when only guests have
    /// been in it for the grace period: guests never keep a huddle alive.</summary>
    /// <param name="ownership">The one under which Meety was asked.</param>
    /// <param name="huddle">The huddle.</param>
    /// <param name="occurrence">The one that runs; a huddle with another one is not changed.</param>
    /// <param name="connections">The meeting's connections, as the reading lists them.</param>
    /// <param name="cancellationToken">Counts until the change begins.</param>
    public async Task<HuddleReading> SeenAsync(
        Ownership ownership, OpenHuddle huddle, string occurrence, IReadOnlyList<MeetingConnection> connections, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(huddle);
        ArgumentNullException.ThrowIfNull(connections);
        List<string> remove = [];
        HuddleEndReason? ended = null;
        await AsHuddleAsync(ownership, huddle, async (scope, row) =>
        {
            (remove, ended) = ([], null);
            if (row.State is not HuddleState.Running || (row.MeetingOccurrence ?? occurrence) != occurrence)
            {
                return;
            }

            DateTimeOffset now = scope.Change.Now;
            row.MeetingOccurrence = occurrence;
            if (row.Deadline is { } limit && now >= limit)
            {
                ended = HuddleEndReason.TimeLimit;
                await HuddleEnding.EndAsync(scope, row, HuddleEndReason.TimeLimit).ConfigureAwait(false);
                return;
            }

            List<HuddlePerson> people = await scope.Database.HuddlePeople.AsTracking().Where(person => person.HuddleId == row.Id)
                .ToListAsync(CancellationToken.None).ConfigureAwait(false);
            bool changed = false;
            HashSet<Guid> members = [.. scope.Members];
            foreach (HuddlePerson person in people)
            {
                List<MeetingConnection> theirs = [.. connections.Where(connection => connection.Participant == person.Participant)];
                if (person.RemovedAt is null && !members.Contains(person.UserId))
                {
                    (person.RemovedAt, changed) = (now, true);
                }

                // A former member stays known, so that a failed disconnection is repeated and they never count as a guest.
                if (person.RemovedAt is not null)
                {
                    remove.AddRange(theirs.Select(connection => connection.Connection));
                    if (person.Present)
                    {
                        (person.Present, changed) = (false, true);
                    }

                    continue;
                }

                bool here = theirs.Count > 0;
                if (here != person.Present)
                {
                    (person.Present, changed) = (here, true);
                }

                if (here && person.FirstSeenAt is null)
                {
                    person.FirstSeenAt = now;
                }
            }

            row.People = people.Count(person => person.FirstSeenAt is not null && person.RemovedAt is null);
            HashSet<string> known = [.. people.Select(person => person.Participant)];
            int guests = connections.Count(connection => !known.Contains(connection.Participant));
            if (guests != row.Guests)
            {
                (row.Guests, changed) = (guests, true);
            }

            bool membersHere = people.Exists(person => person.Present && person.RemovedAt is null);
            row.MembersGoneAt = membersHere || guests == 0 ? null : row.MembersGoneAt ?? now;
            if (row.MembersGoneAt is { } gone && now >= gone + GuestGrace)
            {
                ended = HuddleEndReason.Empty;
                await HuddleEnding.EndAsync(scope, row, HuddleEndReason.Empty, endMeeting: true).ConfigureAwait(false);
                return;
            }

            if (changed)
            {
                // Who is in it is shown in the conversation, but it is no change of its history: no new version.
                scope.Change.TellAboutConversation(row.ConversationId, scope.Members);
            }

            await scope.Database.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        Measure(huddle.Id, ended);
        return new HuddleReading(remove);
    }

    /// <summary>How long guests may stay without a member.</summary>
    public TimeSpan GuestGrace => TimeSpan.FromSeconds(options.Value.GuestGraceSeconds);

    /// <summary>Meety has said that this occurrence of the huddle's meeting has ended, or that it has no such meeting
    /// (<paramref name="occurrence"/> <c>null</c>): the huddle is over, since it was empty.</summary>
    public async Task MeetingEndedAsync(Ownership ownership, OpenHuddle huddle, string? occurrence, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(huddle);
        bool ended = false;
        await AsHuddleAsync(ownership, huddle, async (scope, row) =>
        {
            ended = false;
            if (row.State is not HuddleState.Running || (occurrence is not null && row.MeetingOccurrence != occurrence))
            {
                return;
            }

            ended = true;
            await HuddleEnding.EndAsync(scope, row, HuddleEndReason.Empty).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        Measure(huddle.Id, ended ? HuddleEndReason.Empty : null);
    }

    /// <summary>Another occurrence runs under the huddle's name, so its own is gone: one name, one meeting. The huddle ends, and
    /// so does the meeting that runs, which no huddle has.</summary>
    public async Task ReplacedAsync(Ownership ownership, OpenHuddle huddle, string recorded, string running, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(huddle);
        bool ended = false;
        await AsHuddleAsync(ownership, huddle, async (scope, row) =>
        {
            ended = false;
            if (row.State is not HuddleState.Running || row.MeetingOccurrence != recorded)
            {
                return;
            }

            ended = true;
            row.MeetingOccurrence = running; // So that this one is ended.
            await HuddleEnding.EndAsync(scope, row, HuddleEndReason.Other).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        Measure(huddle.Id, ended ? HuddleEndReason.Other : null);
    }

    /// <summary>A huddle whose meeting did not come by its deadline fails; a meeting that comes later is ended.</summary>
    public Task FailOverdueAsync(Ownership ownership, OpenHuddle huddle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(huddle);
        return AsHuddleAsync(ownership, huddle, async (scope, row) =>
        {
            if (row is { State: HuddleState.Starting, Deadline: { } deadline } && scope.Change.Now >= deadline)
            {
                await HuddleEnding.EndAsync(scope, row, HuddleEndReason.Other).ConfigureAwait(false);
            }
        }, cancellationToken);
    }

    /// <summary>Ends a listed meeting that no huddle needs any more: its huddle is over, or there is none. Decided from the
    /// huddle as it is then; nothing happens if it is open after all, or its end is written already.</summary>
    public Task<bool> EndUnneededAsync(Ownership ownership, Guid huddle, string occurrence, CancellationToken cancellationToken) =>
        changes.RunAsync([], async change =>
        {
            NexusDbContext database = change.Database;
            string reference = Huddle.ReferenceOf(huddle);
            if (await database.Huddles.AnyAsync(
                    row => row.Id == huddle && (row.State == HuddleState.Starting || row.State == HuddleState.Running), CancellationToken.None).ConfigureAwait(false)
                || await database.MeetingEnds.AnyAsync(end => end.Reference == reference && (end.Occurrence == occurrence || end.Occurrence == null), CancellationToken.None)
                    .ConfigureAwait(false))
            {
                return false;
            }

            database.MeetingEnds.Add(new MeetingEnd { Reference = reference, Occurrence = occurrence, CreatedAt = change.Now, NextAttemptAt = change.Now });
            await database.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            return true;
        }, cancellationToken, ownership);

    /// <summary>With the huddle's conversation locked and the huddle read again, tracked. Nothing if either is gone.</summary>
    private Task<bool> AsHuddleAsync(Ownership ownership, OpenHuddle huddle, Func<ConversationScope, Huddle, Task> work, CancellationToken cancellationToken) =>
        access.AsSystemAsync(huddle.Conversation, async scope =>
        {
            if (await scope.Database.Huddles.AsTracking().FirstOrDefaultAsync(row => row.Id == huddle.Id, CancellationToken.None).ConfigureAwait(false) is { } row)
            {
                await work(scope, row).ConfigureAwait(false);
            }
        }, cancellationToken, ownership);

    private void Measure(Guid huddle, HuddleEndReason? ended)
    {
        if (ended is { } reason)
        {
            HuddleService.Ended(logger, huddle, reason);
            Metrics.HuddlesEnded.Add(1, new KeyValuePair<string, object?>("reason", reason.ToString()));
        }
    }
}
