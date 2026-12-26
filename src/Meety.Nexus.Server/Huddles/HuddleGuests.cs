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

    /// <summary>Withdraws the links and disconnects every guest.</summary>
    public async Task<GuestOutcome> RemoveGuestsAsync(SignedInDevice device, Guid huddle, CancellationToken cancellationToken)
    {
        HashSet<string> members = [];
        GuestOutcome outcome = await AsPresentMemberAsync(device, huddle, async (scope, row) =>
        {
            await WithdrawAsync(scope, row.Id).ConfigureAwait(false);
            members = [.. await scope.Database.HuddlePeople.Where(person => person.HuddleId == row.Id).Select(person => person.Participant)
                .ToListAsync(CancellationToken.None).ConfigureAwait(false)];
        }, cancellationToken).ConfigureAwait(false);
        if (outcome is not GuestOutcome.Done)
        {
            return outcome;
        }

        string reference = Huddle.ReferenceOf(huddle);
        MeetingStatus status = await meety.StatusAsync(reference, cancellationToken).ConfigureAwait(false);
        if (status.Presence is MeetingPresence.NoAnswer)
        {
            return GuestOutcome.Unavailable;
        }

        foreach (MeetingConnection guest in status.Connections.Where(connection => !members.Contains(connection.Participant)))
        {
            await meety.RemoveConnectionAsync(reference, guest.Connection, cancellationToken).ConfigureAwait(false);
        }

        readings.Ask(huddle);
        return GuestOutcome.Done;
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

        // Guests come only while a member is there: they never keep a huddle alive.
        List<MeetingConnection> guests = [.. status.Connections.Where(connection => !link.Members.Contains(connection.Participant))];
        if (guests.Count == status.Connections.Count)
        {
            return (GuestOutcome.LinkNotValid, null);
        }

        if (guests.Count >= options.Value.MaxGuests)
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

            List<string> members = await database.HuddlePeople.Where(person => person.HuddleId == found.Id).Select(person => person.Participant)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            string? title = found.Kind is ConversationKind.Channel && found.Name is not null ? $"#{found.Name}" : found.Name;
            return new ValidLink(found.Id, found.MeetingOccurrence, title, [.. members]);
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
                    person => person.HuddleId == huddle && person.UserId == me && (person.Present || person.FirstSeenAt == null), CancellationToken.None)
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

    private sealed record ValidLink(Guid Huddle, string? Occurrence, string? Title, HashSet<string> Members);

    [LoggerMessage(EventId = 3210, Level = LogLevel.Information, Message = "A guest entered huddle {HuddleId}")]
    private static partial void GuestAdmitted(ILogger logger, Guid huddleId);
}
