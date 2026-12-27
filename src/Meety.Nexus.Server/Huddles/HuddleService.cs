using System.Diagnostics;
using Meety.Nexus.Server.Accounts;
using Meety.Nexus.Server.Diagnostics;
using Meety.Nexus.Server.Meetings;
using Meety.Nexus.Server.Messaging;
using Meety.Nexus.Server.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Meety.Nexus.Server.Huddles;

public enum HuddleOutcome
{
    Done,

    /// <summary>No such conversation or huddle, or the own user is not a member.</summary>
    NotFound,

    /// <summary>Direct conversations have calls.</summary>
    Direct,

    ChannelArchived,

    /// <summary>The server has huddles switched off.</summary>
    Off,

    /// <summary>The huddle is over; joining never starts a new one.</summary>
    Over,

    /// <summary>The meeting is being created; ask again in a moment.</summary>
    Starting,

    OwnersOnly,

    /// <summary>Meety has as many meetings as it may have.</summary>
    NoFreeMeeting,

    /// <summary>Meety did not answer, or could not create it.</summary>
    Unavailable,
}

/// <param name="Outcome">What became of the request.</param>
/// <param name="Huddle">The conversation's huddle as it is now, if one starts or runs.</param>
/// <param name="Created">A new one was started; otherwise the running one was found.</param>
public sealed record HuddleResult(HuddleOutcome Outcome, HuddleView? Huddle = null, bool Created = false);

/// <summary>A device may enter the meeting of a running huddle.</summary>
/// <param name="Conversation">Of the huddle.</param>
/// <param name="Additional">The own user is in it from another device already, as far as Nexus has seen.</param>
public sealed record HuddleEntry(Guid Conversation, bool Additional);

/// <summary>Huddles as members start, end and enter them. Every change holds the conversation's lock, so two members who start
/// at once get the same huddle; the database's index makes sure there is never a second one.</summary>
public sealed partial class HuddleService(
    ConversationAccess access, MeetyClient meety, IOptions<HuddleOptions> options, TimeProvider time, ILogger<HuddleService> logger)
{
    /// <summary>How long a huddle may wait for its meeting.</summary>
    public static readonly TimeSpan StartingTime = TimeSpan.FromSeconds(30);

    /// <summary>How long a huddle's meeting stays after the last connection has left: it ends when empty.</summary>
    public static readonly TimeSpan DepartureTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Beyond the time limit, so that Nexus ends it first; Meety's own maximum still applies.</summary>
    private static readonly TimeSpan Overtime = TimeSpan.FromMinutes(10);

    public bool IsOn => options.Value.Enabled;

    /// <summary>Starts a huddle in a group or channel, or finds the one that starts or runs there. A new one waits for its
    /// meeting before the answer.</summary>
    public async Task<HuddleResult> StartAsync(SignedInDevice device, Guid conversation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (!IsOn)
        {
            return new HuddleResult(HuddleOutcome.Off);
        }

        Huddle? created = null;
        HuddleOutcome refused = HuddleOutcome.Done;
        ConversationOutcome outcome = await access.AsMemberAsync(device, conversation, [], async scope =>
        {
            (created, refused) = (null, HuddleOutcome.Done); // The work may run more than once.
            if (Refusal(scope.Conversation) is { } refusal)
            {
                refused = refusal;
                return ConversationOutcome.Done;
            }

            if (await HuddleEnding.OpenAsync(scope.Database, conversation).ConfigureAwait(false) is not null)
            {
                return ConversationOutcome.Done;
            }

            created = new Huddle
            {
                Id = Guid.CreateVersion7(),
                ConversationId = conversation,
                StartedBy = device.User.Id,
                State = HuddleState.Starting,
                CreatedAt = scope.Change.Now,
                Deadline = scope.Change.Now + StartingTime,
            };
            scope.Database.Huddles.Add(created);
            scope.Advance();
            await scope.Database.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            return ConversationOutcome.Done;
        }, cancellationToken).ConfigureAwait(false);
        if (outcome is ConversationOutcome.NotFound)
        {
            return new HuddleResult(HuddleOutcome.NotFound);
        }

        if (refused is not HuddleOutcome.Done)
        {
            return new HuddleResult(refused);
        }

        if (created is not null)
        {
            Metrics.HuddlesStarted.Add(1);
            Started(logger, created.Id);
            refused = await CreateMeetingAsync(created).ConfigureAwait(false);
        }

        HuddleView? view = await ViewAsync(device.User.Id, conversation, cancellationToken).ConfigureAwait(false);
        return new HuddleResult(refused is HuddleOutcome.Done || view is not null ? HuddleOutcome.Done : refused, view, created is not null && view is not null);
    }

    /// <summary>Owners of the conversation end it for everybody.</summary>
    public async Task<HuddleOutcome> EndAsync(SignedInDevice device, Guid huddle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (await ConversationOfAsync(huddle, cancellationToken).ConfigureAwait(false) is not { } conversation)
        {
            return HuddleOutcome.NotFound;
        }

        HuddleOutcome result = HuddleOutcome.Done;
        ConversationOutcome outcome = await access.AsMemberAsync(device, conversation, [], async scope =>
        {
            result = HuddleOutcome.Done;
            if (scope.Me.Role != MemberRole.Owner)
            {
                result = HuddleOutcome.OwnersOnly;
                return ConversationOutcome.Done;
            }

            if (await HuddleEnding.OpenAsync(scope.Database, conversation).ConfigureAwait(false) is not { } open || open.Id != huddle)
            {
                result = HuddleOutcome.Over;
                return ConversationOutcome.Done;
            }

            await HuddleEnding.EndAsync(scope, open, HuddleEndReason.Ended).ConfigureAwait(false);
            return ConversationOutcome.Done;
        }, cancellationToken).ConfigureAwait(false);
        if (outcome is ConversationOutcome.NotFound)
        {
            return HuddleOutcome.NotFound;
        }

        if (result is HuddleOutcome.Done)
        {
            Ended(logger, huddle, HuddleEndReason.Ended);
            Metrics.HuddlesEnded.Add(1, new KeyValuePair<string, object?>("reason", nameof(HuddleEndReason.Ended)));
        }

        return result;
    }

    /// <summary>Whether this device may enter the huddle's meeting now: only members, only while it runs. Checked under the
    /// conversation's lock, also again after Meety has answered: a member removed meanwhile gets no admission.</summary>
    /// <param name="device">Who asks.</param>
    /// <param name="huddle">The huddle.</param>
    /// <param name="admitted">Meety's id of the user after an admission: the meeting's status lists their connections under it.</param>
    /// <param name="cancellationToken">Counts until the change begins.</param>
    internal async Task<(HuddleOutcome Outcome, HuddleEntry? Entry)> EntryAsync(
        SignedInDevice device, Guid huddle, CancellationToken cancellationToken, string? admitted = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (await ConversationOfAsync(huddle, cancellationToken).ConfigureAwait(false) is not { } conversation)
        {
            return (HuddleOutcome.NotFound, null);
        }

        Guid me = device.User.Id;
        (HuddleOutcome, HuddleEntry?) result = (HuddleOutcome.NotFound, null);
        await access.AsMemberAsync(device, conversation, [], async scope =>
        {
            Huddle? open = await HuddleEnding.OpenAsync(scope.Database, conversation).ConfigureAwait(false);
            if (open?.Id != huddle)
            {
                result = (HuddleOutcome.Over, null);
                return ConversationOutcome.Done;
            }

            if (open.State is HuddleState.Starting)
            {
                result = (HuddleOutcome.Starting, null);
                return ConversationOutcome.Done;
            }

            HuddlePerson? person = await scope.Database.HuddlePeople.AsTracking()
                .FirstOrDefaultAsync(row => row.HuddleId == huddle && row.UserId == me, CancellationToken.None).ConfigureAwait(false);
            if (person is null && admitted is not null)
            {
                scope.Database.HuddlePeople.Add(new HuddlePerson { HuddleId = huddle, UserId = me, Participant = admitted });
                await scope.Database.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            }
            else if (person is { RemovedAt: not null } && admitted is not null)
            {
                // A member again, and admitted anew: no longer one to disconnect.
                (person.RemovedAt, person.Present) = (null, false);
                await scope.Database.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            }

            result = (HuddleOutcome.Done, new HuddleEntry(conversation, person is { RemovedAt: null, Present: true }));
            return ConversationOutcome.Done;
        }, cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>The huddle that starts or runs in the conversation, as the user sees it.</summary>
    public Task<HuddleView?> ViewAsync(Guid me, Guid conversation, CancellationToken cancellationToken) =>
        access.ReadAsync(
            async database => (await HuddleViews.OpenAsync(database, me, [conversation], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(conversation),
            cancellationToken);

    /// <summary>Why no huddle can be started here.</summary>
    internal static HuddleOutcome? Refusal(Conversation conversation) => conversation switch
    {
        { Kind: ConversationKind.Direct } => HuddleOutcome.Direct,
        { ArchivedAt: not null } => HuddleOutcome.ChannelArchived,
        _ => null,
    };

    private Task<Guid?> ConversationOfAsync(Guid huddle, CancellationToken cancellationToken) =>
        access.ReadAsync(
            database => database.Huddles.Where(row => row.Id == huddle).Select(row => (Guid?)row.ConversationId).FirstOrDefaultAsync(cancellationToken),
            cancellationToken);

    /// <summary>Asks Meety for the new huddle's meeting and records the answer. Whoever asked waits; a request that is cut off
    /// still finishes. If Nexus stops meanwhile, the huddle fails at its deadline, and a meeting that came is ended.</summary>
    private async Task<HuddleOutcome> CreateMeetingAsync(Huddle huddle)
    {
        using Activity? trace = Traces.Source.StartActivity("nexus.huddle.create");
        int minutes = options.Value.TimeLimitMinutes;
        CallMeetingRequest request = new(
            Huddle.ReferenceOf(huddle.Id), huddle.Deadline!.Value, minutes > 0 ? TimeSpan.FromMinutes(minutes) + Overtime : null);
        using CancellationTokenSource patience = new(StartingTime, time);
        CallMeetingAnswer answer;
        try
        {
            answer = await meety.CreateRestrictedAsync(request, DepartureTimeout, options.Value.MaxConnections, patience.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (patience.IsCancellationRequested)
        {
            answer = new CallMeetingAnswer(null, CallFailure.Unavailable);
        }

        trace?.SetTag("nexus.outcome", answer.Failure?.ToString() ?? "Created");
        bool running = false;
        await access.AsSystemAsync(huddle.ConversationId, async scope =>
        {
            running = false;
            Huddle? row = await scope.Database.Huddles.AsTracking().FirstOrDefaultAsync(found => found.Id == huddle.Id, CancellationToken.None).ConfigureAwait(false);
            if (row is not { State: HuddleState.Starting })
            {
                // Over meanwhile: a meeting that came is not wanted.
                if (answer.Occurrence is { } late)
                {
                    scope.Database.MeetingEnds.Add(new MeetingEnd
                    {
                        Reference = Huddle.ReferenceOf(huddle.Id),
                        Occurrence = late,
                        CreatedAt = scope.Change.Now,
                        NextAttemptAt = scope.Change.Now,
                    });
                    await scope.Database.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
                }

                return;
            }

            if (answer.Occurrence is { } occurrence)
            {
                (row.State, row.ReadyAt, row.MeetingOccurrence) = (HuddleState.Running, scope.Change.Now, occurrence);
                row.Deadline = minutes > 0 ? scope.Change.Now + TimeSpan.FromMinutes(minutes) : null;
                running = true;
            }
            else
            {
                (row.State, row.EndedAt, row.Deadline, row.Failure) = (HuddleState.Failed, scope.Change.Now, null, answer.Failure ?? CallFailure.Unavailable);
            }

            scope.Advance();
            await scope.Database.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        }, CancellationToken.None).ConfigureAwait(false);
        if (running)
        {
            return HuddleOutcome.Done;
        }

        NoMeeting(logger, huddle.Id, answer.Failure ?? CallFailure.Unavailable);
        return answer.Failure is CallFailure.NoFreeMeeting ? HuddleOutcome.NoFreeMeeting : HuddleOutcome.Unavailable;
    }

    [LoggerMessage(EventId = 3200, Level = LogLevel.Information, Message = "Huddle {HuddleId} is starting")]
    private static partial void Started(ILogger logger, Guid huddleId);

    [LoggerMessage(EventId = 3201, Level = LogLevel.Information, Message = "Huddle {HuddleId} has ended: {Reason}")]
    internal static partial void Ended(ILogger logger, Guid huddleId, HuddleEndReason reason);

    [LoggerMessage(EventId = 3202, Level = LogLevel.Warning, Message = "Huddle {HuddleId} gets no meeting: {Failure}")]
    private static partial void NoMeeting(ILogger logger, Guid huddleId, CallFailure failure);
}
