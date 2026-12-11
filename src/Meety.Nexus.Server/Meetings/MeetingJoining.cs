using Meety.Nexus.Server.Accounts;
using Meety.Nexus.Server.Calls;

namespace Meety.Nexus.Server.Meetings;

/// <summary>Hands out what a device needs to enter the meeting of its call: the link, or media credentials.</summary>
public sealed partial class MeetingJoining(CallService calls, MeetingLinks links, MeetyClient meety, ILogger<MeetingJoining> logger)
{
    /// <returns>The link, or the result that says why there is none.</returns>
    public async Task<(CallResult Result, string? Link)> JoinAsync(SignedInDevice device, Guid call, CancellationToken cancellationToken)
    {
        (CallResult result, string? protectedLink) = await calls.MeetingLinkAsync(device, call, cancellationToken).ConfigureAwait(false);
        if (protectedLink is null)
        {
            return (result, null);
        }

        if (links.Unprotect(call, protectedLink) is { } link)
        {
            return (result, link);
        }

        Unreadable(logger, call);
        await calls.EndUnreadableAsync(call, CancellationToken.None).ConfigureAwait(false);
        (result, _) = await calls.MeetingLinkAsync(device, call, cancellationToken).ConfigureAwait(false);
        return (result, null);
    }

    /// <summary>Whoever gets the link now gets credentials, and nobody else.</summary>
    /// <returns>What Meety has answered, or the result that says why it was not asked or its answer is of no use any more.</returns>
    public async Task<(CallResult Result, MediaCredentialsAnswer? Answer)> CredentialsAsync(SignedInDevice device, Guid call, CancellationToken cancellationToken)
    {
        (CallResult result, string? link) = await JoinAsync(device, call, cancellationToken).ConfigureAwait(false);
        if (link is null || result.Call is not { } mine)
        {
            return (result, null);
        }

        // Nobody is locked while Meety is asked. So the call can end or the device be signed out meanwhile.
        MediaCredentialsAnswer answer = await meety.CredentialsAsync(link, device.User.DisplayName, mine.Role, cancellationToken).ConfigureAwait(false);
        (result, string? still) = await calls.MeetingLinkAsync(device, call, cancellationToken).ConfigureAwait(false);
        return (result, still is null ? null : answer);
    }

    [LoggerMessage(EventId = 4200, Level = LogLevel.Error,
        Message = "The link of call {CallId} cannot be decrypted, so the call was ended. The key in the database is missing or was replaced")]
    private static partial void Unreadable(ILogger logger, Guid callId);
}
