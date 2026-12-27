using Meety.Nexus.Server.Meetings;
using Meety.Nexus.Server.Storage;

namespace Meety.Nexus.Server.Huddles;

/// <summary>Huddles whose meeting should be read soon: Meety said that somebody came or went, or something changed in its
/// conversation, such as a member who left. Several hints lead to one reading.</summary>
public sealed class HuddleReadings : INotifier
{
    /// <summary>A conversation that changes often asks for a reading no more often than this.</summary>
    public static readonly TimeSpan ConversationHints = TimeSpan.FromSeconds(10);

    private readonly Lock _lock = new();
    private readonly TimeProvider _time;
    private HashSet<Guid> _huddles = [];
    private Dictionary<Guid, Guid> _running = [];
    private readonly Dictionary<Guid, DateTimeOffset> _hinted = [];

    public HuddleReadings(TimeProvider time) => _time = time;

    public void Ask(Guid huddle)
    {
        lock (_lock)
        {
            _huddles.Add(huddle);
        }
    }

    public void Changed(IReadOnlyDictionary<Guid, long> revisions)
    {
    }

    public void Uncertain(IReadOnlyCollection<Guid> users)
    {
    }

    /// <summary>A member may have left: their connections are removed at the next reading.</summary>
    public void ConversationsChanged(IReadOnlyDictionary<Guid, HashSet<Guid>> news)
    {
        ArgumentNullException.ThrowIfNull(news);
        DateTimeOffset now = _time.GetUtcNow();
        lock (_lock)
        {
            if (_running.Count == 0)
            {
                return;
            }

            foreach (Guid conversation in news.Values.SelectMany(conversations => conversations).Distinct())
            {
                if (_running.TryGetValue(conversation, out Guid huddle)
                    && (!_hinted.TryGetValue(huddle, out DateTimeOffset last) || now - last >= ConversationHints))
                {
                    _hinted[huddle] = now;
                    _huddles.Add(huddle);
                }
            }
        }
    }

    /// <summary>The running huddles, by conversation, as the watcher last saw them.</summary>
    internal void Running(IEnumerable<OpenHuddle> huddles)
    {
        lock (_lock)
        {
            _running = huddles.Where(huddle => huddle.State is HuddleState.Running).ToDictionary(huddle => huddle.Conversation, huddle => huddle.Id);
            foreach (Guid gone in _hinted.Keys.Where(huddle => !_running.ContainsValue(huddle)).ToList())
            {
                _hinted.Remove(gone);
            }
        }
    }

    internal HashSet<Guid> Take()
    {
        lock (_lock)
        {
            (HashSet<Guid> taken, _huddles) = (_huddles, []);
            return taken;
        }
    }

    /// <summary>Taken, but not read: wanted again at the next look.</summary>
    internal void Again(IEnumerable<Guid> huddles)
    {
        lock (_lock)
        {
            _huddles.UnionWith(huddles);
        }
    }
}

/// <summary>Keeps huddles in step with their meetings: ends one whose meeting is over or whose time is up, fails one whose
/// meeting did not come, notes who is in it, and removes people who are no longer members. Only a clear answer counts: if
/// Meety is away, the huddle goes on. Each meeting is read every <see cref="WatchTimes.Between"/>, after hints, and at its
/// time limit.</summary>
public sealed partial class HuddleWatcher(
    HuddleMeetings huddles, MeetyClient meety, DatabaseOwner owner, WatchTimes times, HuddleReadings wanted, TimeProvider time, ILogger<HuddleWatcher> logger)
    : BackgroundService
{
    private Dictionary<Guid, DateTimeOffset> _asked = [];

    /// <summary>Huddles with connections of former members, and how often they were asked to go.</summary>
    private Dictionary<Guid, int> _removing = [];

    /// <summary>Meety did not answer: no reading before then.</summary>
    private DateTimeOffset _quietUntil;
    private bool _failing;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(times.Tick);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                if (owner.Current is { } ownership)
                {
                    await LookAsync(ownership, stoppingToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping. The next start goes on.
        }
    }

    internal async Task LookAsync(Ownership ownership, CancellationToken stoppingToken)
    {
        using CancellationTokenSource ending = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, ownership.Lost);
        if (time.GetUtcNow() < _quietUntil)
        {
            return;
        }

        HashSet<Guid> nudged = wanted.Take();
#pragma warning disable CA1031 // A database or a Meety that is away must not end the watcher.
        try
        {
            List<OpenHuddle> open = await huddles.OpenAsync(ending.Token).ConfigureAwait(false);
            wanted.Running(open);
            Dictionary<Guid, DateTimeOffset> before = _asked;
            _asked = open.Where(huddle => before.ContainsKey(huddle.Id)).ToDictionary(huddle => huddle.Id, huddle => before[huddle.Id]);
            Dictionary<Guid, int> removing = _removing;
            _removing = open.Where(huddle => removing.ContainsKey(huddle.Id)).ToDictionary(huddle => huddle.Id, huddle => removing[huddle.Id]);
            nudged.IntersectWith(open.Select(huddle => huddle.Id));
            foreach (OpenHuddle huddle in open)
            {
                DateTimeOffset now = time.GetUtcNow();
                if (huddle.State is HuddleState.Starting)
                {
                    if (huddle.Deadline is { } deadline && now >= deadline)
                    {
                        await huddles.FailOverdueAsync(ownership, huddle, ending.Token).ConfigureAwait(false);
                    }

                    continue;
                }

                DateTimeOffset last = _asked.TryGetValue(huddle.Id, out DateTimeOffset asked) ? asked : huddle.Since;
                DateTimeOffset? graceOver = huddle.MembersGoneAt + huddles.GuestGrace;
                bool due = nudged.Contains(huddle.Id) || now >= last + times.Between
                    || (huddle.Deadline is { } limit && now >= limit && (last < limit || now >= last + times.Retry))
                    || (graceOver is { } over && now >= over && (last < over || now >= last + times.Retry))
                    || (_removing.TryGetValue(huddle.Id, out int attempts) && now >= last + Backoff(attempts));
                if (!due)
                {
                    continue;
                }

                _asked[huddle.Id] = now;
                if (await ReadAsync(ownership, huddle, ending.Token).ConfigureAwait(false))
                {
                    _quietUntil = now + times.Retry;
                    break; // Meety is away: it would not say more about the others now.
                }

                nudged.Remove(huddle.Id);
            }

            _failing = false;
        }
        catch (OperationCanceledException) when (ending.IsCancellationRequested)
        {
            // Another server may have the database now.
        }
        catch (Exception exception)
        {
            if (!_failing)
            {
                _failing = true;
                CannotLook(logger, exception);
            }
        }
        finally
        {
            wanted.Again(nudged); // Those not read: a failed round loses no hint.
        }
#pragma warning restore CA1031
    }

    /// <summary>Until the next reading of a huddle with former members still connected: from <see cref="WatchTimes.Retry"/>,
    /// twice as long each time, at most <see cref="WatchTimes.Between"/>.</summary>
    private TimeSpan Backoff(int attempts)
    {
        TimeSpan wait = times.Retry * Math.Pow(2, Math.Min(attempts - 1, 8));
        return wait < times.Between ? wait : times.Between;
    }

    /// <returns>Whether Meety is away.</returns>
    private async Task<bool> ReadAsync(Ownership ownership, OpenHuddle huddle, CancellationToken ending)
    {
        string reference = Huddle.ReferenceOf(huddle.Id);
        MeetingStatus status = await meety.StatusAsync(reference, ending).ConfigureAwait(false);
        switch (status.Presence)
        {
            case MeetingPresence.Absent:
                await huddles.MeetingEndedAsync(ownership, huddle, null, ending).ConfigureAwait(false);
                break;

            // One name, one meeting: another occurrence means that the huddle's own has ended.
            case MeetingPresence.Running when huddle.Occurrence is { } recorded && status.Occurrence != recorded:
                await huddles.ReplacedAsync(ownership, huddle, recorded, status.Occurrence!, ending).ConfigureAwait(false);
                break;
            case MeetingPresence.Running:
                HuddleReading reading = await huddles.SeenAsync(ownership, huddle, status.Occurrence!, status.Connections, ending).ConfigureAwait(false);
                foreach (string connection in reading.Remove)
                {
                    // Disconnection, not revocation; a reading soon repeats it while they are still listed.
                    await meety.RemoveConnectionAsync(reference, connection, ending).ConfigureAwait(false);
                }

                if (reading.Remove.Count > 0)
                {
                    _removing[huddle.Id] = _removing.GetValueOrDefault(huddle.Id) + 1;
                }
                else
                {
                    _removing.Remove(huddle.Id);
                }

                break;
        }

        return status.Away;
    }

    [LoggerMessage(EventId = 3203, Level = LogLevel.Warning, Message = "It cannot be checked at the moment whether huddles are over; trying again")]
    private static partial void CannotLook(ILogger logger, Exception exception);
}

/// <summary>Meety's notifications and the cleanup of its listing, for the meetings of huddles.</summary>
public sealed partial class HuddleFollower(
    HuddleMeetings huddles, HuddleReadings readings, MeetyClient meety, CleanupTimes times, TimeProvider time, ILogger<HuddleFollower> logger)
    : IMeetingFollower
{
    public string Prefix => Huddle.ReferencePrefix;

    public async Task MeetingEndedAsync(Ownership ownership, string meeting, string occurrence, CancellationToken cancellationToken)
    {
        if (Huddle.OfReference(meeting) is { } id
            && (await huddles.OpenAsync(cancellationToken).ConfigureAwait(false)).Find(huddle => huddle.Id == id) is { } open)
        {
            await huddles.MeetingEndedAsync(ownership, open, occurrence, cancellationToken).ConfigureAwait(false);
        }
    }

    public void ConnectionsChanged(string meeting)
    {
        if (Huddle.OfReference(meeting) is { } id)
        {
            readings.Ask(id);
        }
    }

    /// <summary>As for calls: a final huddle, or none for longer than a meeting could be in the making, needs no meeting; a
    /// running one whose recorded occurrence is not the listed one is checked by a current status first.</summary>
    public async Task CleanAsync(Ownership ownership, IReadOnlyList<ListedMeeting> listed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listed);
        List<(ListedMeeting Meeting, Guid Huddle)> ours = [.. listed
            .Select(meeting => (Meeting: meeting, Huddle: Huddle.OfReference(meeting.Id)))
            .Where(pair => pair.Huddle is not null).Select(pair => (pair.Meeting, pair.Huddle!.Value))];
        if (ours.Count == 0)
        {
            return;
        }

        Dictionary<Guid, (HuddleState State, string? Occurrence)> known =
            await huddles.OfMeetingsAsync([.. ours.Select(pair => pair.Huddle)], cancellationToken).ConfigureAwait(false);
        List<OpenHuddle>? open = null;
        foreach ((ListedMeeting meeting, Guid huddle) in ours)
        {
            (HuddleState State, string? Occurrence)? found = known.TryGetValue(huddle, out var row) ? row : null;
            switch (found)
            {
                case null when time.GetUtcNow() - meeting.CreatedAt > times.OrphanAfter:
                case { State: HuddleState.Ended or HuddleState.Failed }:
                    if (await huddles.EndUnneededAsync(ownership, huddle, meeting.Occurrence, cancellationToken).ConfigureAwait(false))
                    {
                        Ended(logger, found is null ? "has no huddle" : "belongs to a huddle that is over");
                    }

                    break;

                case { State: HuddleState.Running, Occurrence: { } recorded } when recorded != meeting.Occurrence:
                    open ??= await huddles.OpenAsync(cancellationToken).ConfigureAwait(false);
                    if (open.Find(candidate => candidate.Id == huddle) is not { } running)
                    {
                        break;
                    }

                    MeetingStatus status = await meety.StatusAsync(meeting.Id, cancellationToken).ConfigureAwait(false);
                    if (status.Presence is MeetingPresence.Absent)
                    {
                        await huddles.MeetingEndedAsync(ownership, running, null, cancellationToken).ConfigureAwait(false);
                    }
                    else if (status.Presence is MeetingPresence.Running && status.Occurrence != recorded)
                    {
                        await huddles.ReplacedAsync(ownership, running, recorded, status.Occurrence!, cancellationToken).ConfigureAwait(false);
                    }

                    break;

                    // Younger orphans, starting huddles, running ones with this or no occurrence yet: kept.
            }
        }
    }

    [LoggerMessage(EventId = 3204, Level = LogLevel.Information, Message = "A meeting of a huddle is ended: it {Why}")]
    private static partial void Ended(ILogger logger, string why);
}
