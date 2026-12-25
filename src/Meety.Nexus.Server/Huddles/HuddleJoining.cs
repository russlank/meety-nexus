using Meety.Nexus.Server.Accounts;
using Meety.Nexus.Server.Hosting;
using Meety.Nexus.Server.Meetings;
using Meety.Nexus.Server.Storage;

namespace Meety.Nexus.Server.Huddles;

/// <summary>What a device gets to enter a huddle: a link of its own, media credentials, or why there is none.</summary>
/// <param name="Outcome">Whether it may enter now; otherwise why not.</param>
/// <param name="Admission">Only when it may: Meety's answer.</param>
/// <param name="Additional">The user is in the huddle from another device already: this one enters with everything off.</param>
public sealed record HuddleJoinOutcome(HuddleOutcome Outcome, AdmissionAnswer? Admission, bool Additional = false);

/// <summary>Asks Meety for an admission for a member's device: each one a connection of its own, as the same participant,
/// so that all devices of a user count as one person. Nexus keeps none of them.</summary>
public sealed class HuddleJoining(HuddleService huddles, MeetyClient meety, PublicAddress address)
{
    /// <summary>A link for Meety's page on this device: the first connection of the user with the microphone on and the camera
    /// off, one more from another device with everything off.</summary>
    public Task<HuddleJoinOutcome> JoinAsync(SignedInDevice device, Guid huddle, Departure departure, CancellationToken cancellationToken) =>
        AdmitAsync(device, huddle, (additional, displayName, participant) => additional
            ? new AdmissionRequest(
                participant, displayName, Sound: false, JoinDirectly: true, ExpiresIn: MeetingJoining.LinkLifetime,
                OnLeave: MeetingJoining.Leave(departure), ReturnUrl: MeetingJoining.Back(address, departure))
            : new AdmissionRequest(
                participant, displayName, Microphone: true, JoinDirectly: true, ExpiresIn: MeetingJoining.LinkLifetime,
                OnLeave: MeetingJoining.Leave(departure), ReturnUrl: MeetingJoining.Back(address, departure)),
            cancellationToken);

    /// <summary>A personal link for another browser, which needs no Nexus: the same user, everything off, Meety's page first.
    /// Anyone with it can join as the user while it is valid.</summary>
    public Task<HuddleJoinOutcome> ElsewhereAsync(SignedInDevice device, Guid huddle, CancellationToken cancellationToken) =>
        AdmitAsync(device, huddle, (_, displayName, participant) => new AdmissionRequest(
            participant, displayName, Sound: false, ExpiresIn: MeetingJoining.ElsewhereLifetime, OnLeave: LeaveAction.Stay), cancellationToken);

    /// <summary>Media credentials for a client of one's own, under the same conditions as the link.</summary>
    public Task<HuddleJoinOutcome> CredentialsAsync(SignedInDevice device, Guid huddle, CancellationToken cancellationToken) =>
        AdmitAsync(device, huddle, (_, displayName, participant) => new AdmissionRequest(participant, displayName, Credentials: true), cancellationToken);

    private async Task<HuddleJoinOutcome> AdmitAsync(
        SignedInDevice device, Guid huddle, Func<bool, string, string, AdmissionRequest> admission, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        (HuddleOutcome outcome, HuddleEntry? entry) = await huddles.EntryAsync(device, huddle, cancellationToken).ConfigureAwait(false);
        if (entry is not { } may)
        {
            return new HuddleJoinOutcome(outcome, null);
        }

        // Nobody is locked while Meety is asked, so the huddle can end or the member be removed meanwhile: asked again below.
        string participant = device.User.Id.ToString("N");
        AdmissionAnswer answer = await meety.AdmitAsync(
            Huddle.ReferenceOf(huddle), admission(may.Additional, device.User.DisplayName, participant), cancellationToken).ConfigureAwait(false);
        (outcome, entry) = await huddles.EntryAsync(device, huddle, cancellationToken, answer.Failure is null ? answer.Participant : null).ConfigureAwait(false);
        return new HuddleJoinOutcome(outcome, entry is null ? null : answer, may.Additional);
    }
}
