using System.Globalization;

namespace Meety.Nexus.Server.Storage;

public enum HuddleState
{
    /// <summary>Meety is being asked for the meeting.</summary>
    Starting,

    /// <summary>The meeting is there; members join and leave as they like.</summary>
    Running,

    // From here on final.
    Ended,

    /// <summary>No meeting came: Meety had none free or did not answer in time.</summary>
    Failed,
}

/// <summary>Why a huddle that had a meeting is over.</summary>
public enum HuddleEndReason
{
    /// <summary>Nobody was in it any more, or nobody came: Meety ended its meeting.</summary>
    Empty,

    /// <summary>An owner of the conversation or the administrator ended it for everybody.</summary>
    Ended,

    /// <summary>It ran as long as it may.</summary>
    TimeLimit,

    /// <summary>Its channel was archived, or the conversation deleted.</summary>
    Closed,

    /// <summary>Anything else, such as a meeting that was replaced.</summary>
    Other,
}

/// <summary>A meeting of the members of a group or channel, without ringing. At most one runs per conversation. The row stays
/// after the end, for the history entry; who was in it does not.</summary>
public sealed class Huddle
{
    public const string ReferencePrefix = "huddle:";

    public required Guid Id { get; init; }

    public required Guid ConversationId { get; init; }

    /// <summary><c>null</c> once that account is deleted.</summary>
    public Guid? StartedBy { get; init; }

    public required HuddleState State { get; set; }

    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>When the meeting was there.</summary>
    public DateTimeOffset? ReadyAt { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>Only for <see cref="HuddleState.Ended"/>.</summary>
    public HuddleEndReason? EndReason { get; set; }

    /// <summary>Only for <see cref="HuddleState.Failed"/>.</summary>
    public CallFailure? Failure { get; set; }

    /// <summary>While starting: by when the meeting has to be there. While running: the time limit, if there is one.</summary>
    public DateTimeOffset? Deadline { get; set; }

    /// <summary>The life of the meeting in Meety, only while running; <c>null</c> until Meety has said it.</summary>
    public string? MeetingOccurrence { get; set; }

    /// <summary>Different people seen in the meeting so far.</summary>
    public int People { get; set; }

    /// <summary>Guests in the meeting, as the last reading saw them.</summary>
    public int Guests { get; set; }

    /// <summary>Since when only guests are in the meeting; <c>null</c> while a member is there. Guests never keep a huddle alive.</summary>
    public DateTimeOffset? MembersGoneAt { get; set; }

    /// <summary>The meeting's id at Meety.</summary>
    public static string ReferenceOf(Guid huddle) => string.Create(CultureInfo.InvariantCulture, $"{ReferencePrefix}{huddle:N}");

    /// <returns>The huddle of a meeting's id, or <c>null</c> if it is no huddle's.</returns>
    public static Guid? OfReference(string meeting) =>
        meeting is not null && meeting.StartsWith(ReferencePrefix, StringComparison.Ordinal)
        && Guid.TryParseExact(meeting.AsSpan(ReferencePrefix.Length), "N", out Guid huddle) ? huddle : null;
}

/// <summary>A member admitted to a running huddle: Meety's id of them in the meeting, and whether the last reading saw
/// them there. Removed when the huddle is over.</summary>
public sealed class HuddlePerson
{
    public required Guid HuddleId { get; init; }

    public required Guid UserId { get; init; }

    /// <summary>Meety's id of the person in the meeting: the meeting's status lists their connections under it.</summary>
    public required string Participant { get; init; }

    /// <summary>When a reading saw them first; <c>null</c> while only admitted.</summary>
    public DateTimeOffset? FirstSeenAt { get; set; }

    /// <summary>As the last reading says.</summary>
    public bool Present { get; set; }

    /// <summary>Since when they are no longer a member: no access, counted neither as a member nor as a guest, and their
    /// connections are removed at each reading while listed. Kept until the huddle ends, or a new admission as a member.</summary>
    public DateTimeOffset? RemovedAt { get; set; }
}

/// <summary>A link that lets guests into a running huddle until it expires, is withdrawn or the huddle is over. Only the hash
/// of its token is kept.</summary>
public sealed class HuddleGuestLink
{
    public required Guid Id { get; init; }

    public required Guid HuddleId { get; init; }

    /// <summary>Of the whole token, tag included.</summary>
    public required byte[] TokenHash { get; init; }

    /// <summary><c>null</c> once that account is deleted.</summary>
    public Guid? CreatedBy { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Until then it can be used to enter.</summary>
    public required DateTimeOffset ExpiresAt { get; init; }

    public DateTimeOffset? WithdrawnAt { get; set; }
}
