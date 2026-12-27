using System.Globalization;
using System.Security.Cryptography;
using Meety.Nexus.Server.Accounts;
using Meety.Nexus.Server.Diagnostics;
using Meety.Nexus.Server.Hosting;
using Meety.Nexus.Server.Meetings;
using Meety.Nexus.Server.Messaging;
using Meety.Nexus.Server.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Meety.Nexus.Server.Huddles;

public enum GuestOutcome
{
    Done,

    /// <summary>No such huddle, or the own user is not a member of its conversation.</summary>
    NotFound,

    /// <summary>The server lets no guests in.</summary>
    Off,

    /// <summary>The huddle is over, or still starting.</summary>
    Over,

    /// <summary>Only those in the huddle invite guests and decide about them.</summary>
    NotInHuddle,

    /// <summary>Unknown, expired or withdrawn, or the huddle is over or has no member in it: the guest is not told which.</summary>
    LinkNotValid,

    /// <summary>The huddle has as many guests as it may, or no place at all.</summary>
    Full,

    InvalidName,

    Unavailable,

    /// <summary>The guest links are withdrawn, but not every guest is known to be gone: Meety did not answer, or a disconnection
    /// failed. Asking again is safe.</summary>
    RemovalUnconfirmed,
}

/// <summary>A guest link and until when it lets guests in.</summary>
public sealed record GuestLink(string Link, DateTimeOffset ExpiresAt);

/// <summary>Guests of huddles: members in a huddle make links that let guests in for a while; a guest names themselves on
/// Nexus's guest page and gets an admission to the meeting from Meety, with "(guest)" after the name. Guests have no account,
/// and Nexus keeps no name of theirs.</summary>
public sealed partial class HuddleGuests(
    ConversationAccess access, Secrets secrets, MeetyClient meety, PublicAddress address, HuddleReadings readings,
    IOptions<HuddleOptions> options, TimeProvider time, ILogger<HuddleGuests> logger)
{
    /// <summary>The longest name a guest types; " (guest)" follows it, within Meety's 64 characters.</summary>
    public const int MaxNameLength = 50;

    public const string Suffix = " (guest)";

    /// <summary>How long Meety's link for a guest can be used to enter: the guest opens it at once.</summary>
    public static readonly TimeSpan AdmissionLifetime = MeetingJoining.ElsewhereLifetime;

    public bool IsOn => options.Value.Guests;

    /// <summary>A new guest link, for a member who is in the huddle now.</summary>
    public async Task<(GuestOutcome Outcome, GuestLink? Link)> CreateLinkAsync(SignedInDevice device, Guid huddle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (!IsOn)
        {
            return (GuestOutcome.Off, null);
        }

        string token = secrets.NewToken(SecretPurpose.HuddleGuest);
        GuestLink? link = null;
        GuestOutcome outcome = await AsPresentMemberAsync(device, huddle, async (scope, row) =>
        {
            DateTimeOffset now = scope.Change.Now;
            DateTimeOffset expires = now + TimeSpan.FromMinutes(options.Value.GuestLinkMinutes);
            if (row.Deadline is { } limit && limit < expires)
            {
                expires = limit;
            }

            scope.Database.HuddleGuestLinks.Add(new HuddleGuestLink
            {
                Id = Guid.CreateVersion7(),
                HuddleId = row.Id,
                TokenHash = Secrets.HashOfIssued(token),
                CreatedBy = device.User.Id,
                CreatedAt = now,
                ExpiresAt = expires,
            });
            await scope.Database.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            link = new GuestLink(address.GuestLink(token), expires);
        }, cancellationToken).ConfigureAwait(false);
        return (outcome, link);
    }

    /// <summary>Withdraws every guest link of the huddle; guests inside stay.</summary>
    public Task<GuestOutcome> WithdrawLinksAsync(SignedInDevice device, Guid huddle, CancellationToken cancellationToken) =>
        AsPresentMemberAsync(device, huddle, (scope, row) => WithdrawAsync(scope, row.Id), cancellationToken);

    /// <summary>Withdraws the links and disconnects everybody in the huddle's meeting who is not a member: guests, and former
    /// members still connected. Done only when each of them is known to be disconnected, as Meety's reading listed them; links
    /// stay withdrawn either way. Admissions issued before still work until they expire.</summary>
    public async Task<GuestOutcome> RemoveGuestsAsync(SignedInDevice device, Guid huddle, CancellationToken cancellationToken)
    {
        string? occurrence = null;
        GuestOutcome outcome = await AsPresentMemberAsync(device, huddle, async (scope, row) =>
        {
            occurrence = row.MeetingOccurrence;
            await WithdrawAsync(scope, row.Id).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        if (outcome is not GuestOutcome.Done)
        {
            return outcome;
        }

        try
        {
            string reference = Huddle.ReferenceOf(huddle);
            MeetingStatus status = await meety.StatusAsync(reference, cancellationToken).ConfigureAwait(false);
            if (status.Presence is MeetingPresence.NoAnswer)
            {
                return GuestOutcome.RemovalUnconfirmed;
            }

            // No meeting, or another one under the name: nobody of this huddle's is connected, and the other is not touched.
            if (status.Presence is not MeetingPresence.Running || (occurrence is not null && status.Occurrence != occurrence))
            {
                return GuestOutcome.Done;
            }

            // Read after the status: whoever it lists as a member was admitted, and so known, before.
            HashSet<string> members = await MembersAsync(huddle, cancellationToken).ConfigureAwait(false);
            bool[] removed = await Task.WhenAll(status.Connections.Where(connection => !members.Contains(connection.Participant))
                .Select(connection => meety.RemoveConnectionAsync(reference, connection.Connection, cancellationToken))).ConfigureAwait(false);
            if (Array.IndexOf(removed, false) >= 0)
            {
                GuestsNotRemoved(logger, huddle, removed.Count(done => !done), removed.Length);
                return GuestOutcome.RemovalUnconfirmed;
            }

            return GuestOutcome.Done;
        }
        finally
        {
            readings.Ask(huddle);
        }
    }

    /// <summary>What the guest page shows before the guest names themselves: where the link leads.</summary>
    /// <returns>The name of the group or channel; <c>null</c> for a group without one.</returns>
    public async Task<(GuestOutcome Outcome, string? Title)> InspectAsync(string? token, CancellationToken cancellationToken)
    {
        ValidLink? link = await ValidAsync(token, cancellationToken).ConfigureAwait(false);
        return link is null ? (GuestOutcome.LinkNotValid, null) : (GuestOutcome.Done, link.Title);
    }

    /// <summary>Lets a guest in: an admission of their own in the huddle's meeting, devices off, Meety's page first.</summary>
    public async Task<(GuestOutcome Outcome, AdmissionAnswer? Admission)> AdmitAsync(string? token, string? name, CancellationToken cancellationToken)
    {
        ValidLink? link = await ValidAsync(token, cancellationToken).ConfigureAwait(false);
        if (link is null)
        {
            return (GuestOutcome.LinkNotValid, null);
        }

        if (Names.Clean(name, MaxNameLength) is not { } clean)
        {
            return (GuestOutcome.InvalidName, null);
        }

        string reference = Huddle.ReferenceOf(link.Huddle);
        MeetingStatus status = await meety.StatusAsync(reference, cancellationToken).ConfigureAwait(false);
        if (status.Presence is MeetingPresence.NoAnswer)
        {
            return (GuestOutcome.Unavailable, null);
        }

        if (status.Presence is not MeetingPresence.Running || status.Occurrence != link.Occurrence)
        {
            return (GuestOutcome.LinkNotValid, null);
        }

        // Guests come only while a member is there: they never keep a huddle alive. Former members are neither.
        if (!status.Connections.Any(connection => link.Members.Contains(connection.Participant)))
        {
            return (GuestOutcome.LinkNotValid, null);
        }

        // The guests connected now; admissions issued but not used yet do not count (doc/client-api.md).
        if (status.Connections.Count(connection => !link.Members.Contains(connection.Participant) && !link.Former.Contains(connection.Participant))
            >= options.Value.MaxGuests)
        {
            return (GuestOutcome.Full, null);
        }

        string participant = string.Create(CultureInfo.InvariantCulture, $"guest-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16))}");
        AdmissionAnswer answer = await meety.AdmitAsync(
            reference, new AdmissionRequest(participant, clean + Suffix, ExpiresIn: AdmissionLifetime, OnLeave: LeaveAction.Stay), cancellationToken)
            .ConfigureAwait(false);
        if (answer.Failure is { } failure)
        {
            return (failure switch
            {
                AdmissionFailure.Absent => GuestOutcome.LinkNotValid,
                AdmissionFailure.Full => GuestOutcome.Full,
                _ => GuestOutcome.Unavailable,
            }, null);
        }

        // Withdrawn, expired or ended meanwhile: the admission is not handed out, and expires unused.
        if (await ValidAsync(token, cancellationToken).ConfigureAwait(false) is not { } still || still.Huddle != link.Huddle || still.Occurrence != link.Occurrence)
        {
            return (GuestOutcome.LinkNotValid, null);
        }

        Metrics.HuddleGuests.Add(1);
        GuestAdmitted(logger, link.Huddle);
        readings.Ask(link.Huddle);
        return (GuestOutcome.Done, answer);
    }

    /// <summary>A link that lets guests in now, with what admitting needs; <c>null</c> otherwise.</summary>
    private async Task<ValidLink?> ValidAsync(string? token, CancellationToken cancellationToken)
    {
        // Form and tag first, in memory: a forged link costs no database work.
        if (secrets.CheckToken(SecretPurpose.HuddleGuest, token) is not { } check || !IsOn)
        {
            return null;
        }

        byte[] hash = check.Former ?? check.Hash;
        DateTimeOffset now = time.GetUtcNow();
        return await access.ReadAsync(async database =>
        {
            var found = await (
                from link in database.HuddleGuestLinks
                where link.TokenHash == hash && link.WithdrawnAt == null && link.ExpiresAt > now
                join huddle in database.Huddles on link.HuddleId equals huddle.Id
                where huddle.State == HuddleState.Running
                join conversation in database.Conversations on huddle.ConversationId equals conversation.Id
                select new { huddle.Id, huddle.MeetingOccurrence, conversation.Kind, conversation.Name })
                .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (found is null)
            {
                return null;
            }

            var people = await database.HuddlePeople.Where(person => person.HuddleId == found.Id)
                .Select(person => new { person.Participant, Former = person.RemovedAt != null }).ToListAsync(cancellationToken).ConfigureAwait(false);
            string? title = found.Kind is ConversationKind.Channel && found.Name is not null ? $"#{found.Name}" : found.Name;
            return new ValidLink(
                found.Id, found.MeetingOccurrence, title, [.. people.Where(person => !person.Former).Select(person => person.Participant)],
                [.. people.Where(person => person.Former).Select(person => person.Participant)]);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Runs work for a member who is in the running huddle now: present in the last reading, or admitted and not seen
    /// yet.</summary>
    private async Task<GuestOutcome> AsPresentMemberAsync(
        SignedInDevice device, Guid huddle, Func<MemberScope, Huddle, Task> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        Guid? conversation = await access.ReadAsync(
            database => database.Huddles.Where(row => row.Id == huddle).Select(row => (Guid?)row.ConversationId).FirstOrDefaultAsync(cancellationToken),
            cancellationToken).ConfigureAwait(false);
        if (conversation is not { } id)
        {
            return GuestOutcome.NotFound;
        }

        Guid me = device.User.Id;
        GuestOutcome result = GuestOutcome.Done;
        ConversationOutcome outcome = await access.AsMemberAsync(device, id, [], async scope =>
        {
            result = GuestOutcome.Done;
            if (await HuddleEnding.OpenAsync(scope.Database, id).ConfigureAwait(false) is not { State: HuddleState.Running } open || open.Id != huddle)
            {
                result = GuestOutcome.Over;
                return ConversationOutcome.Done;
            }

            if (!await scope.Database.HuddlePeople.AnyAsync(
                    person => person.HuddleId == huddle && person.UserId == me && person.RemovedAt == null
                        && (person.Present || person.FirstSeenAt == null), CancellationToken.None)
                    .ConfigureAwait(false))
            {
                result = GuestOutcome.NotInHuddle;
                return ConversationOutcome.Done;
            }

            await work(scope, open).ConfigureAwait(false);
            return ConversationOutcome.Done;
        }, cancellationToken).ConfigureAwait(false);
        return outcome is ConversationOutcome.NotFound ? GuestOutcome.NotFound : result;
    }

    private static async Task WithdrawAsync(MemberScope scope, Guid huddle)
    {
        DateTimeOffset now = scope.Change.Now;
        await scope.Database.HuddleGuestLinks.Where(link => link.HuddleId == huddle && link.WithdrawnAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(link => link.WithdrawnAt, now), CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Meety's ids of the huddle's members, former ones not included.</summary>
    private async Task<HashSet<string>> MembersAsync(Guid huddle, CancellationToken cancellationToken) =>
        [.. await access.ReadAsync(
            database => database.HuddlePeople.Where(person => person.HuddleId == huddle && person.RemovedAt == null).Select(person => person.Participant)
                .ToListAsync(cancellationToken),
            cancellationToken).ConfigureAwait(false)];

    /// <param name="Huddle">Its id.</param>
    /// <param name="Occurrence">Of its meeting, once known.</param>
    /// <param name="Title">What the guest page shows.</param>
    /// <param name="Members">Meety's ids of the members.</param>
    /// <param name="Former">Of people who were members: neither members nor guests.</param>
    private sealed record ValidLink(Guid Huddle, string? Occurrence, string? Title, HashSet<string> Members, HashSet<string> Former);

    [LoggerMessage(EventId = 3210, Level = LogLevel.Information, Message = "A guest admission was issued for huddle {HuddleId}")]
    private static partial void GuestAdmitted(ILogger logger, Guid huddleId);

    [LoggerMessage(EventId = 3211, Level = LogLevel.Warning,
        Message = "Guests of huddle {HuddleId}: {Failed} of {Total} disconnections failed; the guest links are withdrawn")]
    private static partial void GuestsNotRemoved(ILogger logger, Guid huddleId, int failed, int total);
}
