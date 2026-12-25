using Meety.Nexus.Server.Storage;

namespace Meety.Nexus.Server.Meetings;

/// <summary>A part of Nexus that owns meetings of its own kind besides calls, named with a prefix of their own (such as
/// <c>huddle:</c>). Meety's notifications about them and the cleanup of the listing are passed on to it; what a meeting
/// means stays with it.</summary>
public interface IMeetingFollower
{
    /// <summary>The start of the ids of its meetings, such as <c>huddle:</c>.</summary>
    string Prefix { get; }

    /// <summary>Meety says that this occurrence of the meeting has ended.</summary>
    Task MeetingEndedAsync(Ownership ownership, string meeting, string occurrence, CancellationToken cancellationToken);

    /// <summary>Somebody came or went: a hint to read the meeting soon.</summary>
    void ConnectionsChanged(string meeting);

    /// <summary>Ends what of the listed meetings with its prefix nothing needs any more. The listing can be stale: nothing
    /// destructive may rest on it alone.</summary>
    Task CleanAsync(Ownership ownership, IReadOnlyList<ListedMeeting> listed, CancellationToken cancellationToken);
}
