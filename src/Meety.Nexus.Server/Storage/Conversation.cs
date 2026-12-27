namespace Meety.Nexus.Server.Storage;

public enum ConversationKind
{
    /// <summary>Two users, always the same two.</summary>
    Direct,

    /// <summary>Members that its owners choose; it may have a name.</summary>
    Group,

    /// <summary>Named and lasting, unique by its name: public ones are found and joined by every user, private ones by
    /// invitation. It stays when its members leave; it is archived rather than deleted.</summary>
    Channel,
}

/// <summary>Who can find and join a channel.</summary>
public enum ChannelVisibility
{
    /// <summary>Every user of the installation finds it and joins by themselves.</summary>
    Public,

    /// <summary>Only its owners add members; others learn nothing of it.</summary>
    Private,
}

/// <summary>Which new messages of a conversation reach a member as notifications. Unread counts are not affected.</summary>
public enum NotifyLevel
{
    All,

    /// <summary>Only messages that mention the member, or everybody there.</summary>
    Mentions,

    Nothing,
}

/// <summary>What new members of a group can read.</summary>
public enum HistoryRule
{
    /// <summary>Only what is written after they have joined.</summary>
    Joined,

    /// <summary>Everything that is still there.</summary>
    All,
}

public enum MemberRole
{
    Member,

    /// <summary>Adds and removes members, renames, chooses the history rule.</summary>
    Owner,
}

public enum MessageKind
{
    Text,

    /// <summary>A huddle that has ended: no text, no author; its facts come from the huddle.</summary>
    Huddle,
}

/// <summary>A private place to write in: its members, and their messages. The row is also the lock for everything in it,
/// taken after the row of the acting user (see <see cref="Changes"/>), so changes to one conversation happen one after
/// another and commit in the order of <see cref="Version"/>.</summary>
public sealed class Conversation
{
    public const int MaxNameLength = 80;
    public const int MaxTopicLength = 250;

    public required Guid Id { get; init; }

    public required ConversationKind Kind { get; init; }

    /// <summary>Of a group (optional) or a channel (required); a direct conversation has none.</summary>
    public string? Name { get; set; }

    /// <summary>Of a channel: its name as it is compared (lower case, see <c>Messaging.ChannelNames</c>), unique in the installation.</summary>
    public string? NameKey { get; set; }

    /// <summary>Of a channel; others have none.</summary>
    public ChannelVisibility? Visibility { get; set; }

    /// <summary>A line about a channel, shown with its name.</summary>
    public string? Topic { get; set; }

    /// <summary>Of a channel: since when it is read-only. It stays findable and can be restored.</summary>
    public DateTimeOffset? ArchivedAt { get; set; }

    /// <summary>Of a channel: every new user becomes a member.</summary>
    public bool JoinsNewUsers { get; set; }

    /// <summary>Of a direct conversation: both user IDs, the smaller first, so that a pair has one conversation.</summary>
    public string? PairKey { get; init; }

    public HistoryRule History { get; set; }

    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>The sequence of the newest message; 0 before the first.</summary>
    public long LastSequence { get; set; }

    /// <summary>Grows with every change: a message, an edit, a deletion, members, name or rule.</summary>
    public long Version { get; set; }

    /// <summary>Of the newest message, or of the creation. The list of conversations is in this order.</summary>
    public required DateTimeOffset ActiveAt { get; set; }
}

/// <summary>A user in a conversation. Leaving deletes the row, so the conversation is gone for them.</summary>
public sealed class ConversationMember
{
    public required Guid ConversationId { get; init; }

    public required Guid UserId { get; init; }

    public MemberRole Role { get; set; }

    public required DateTimeOffset JoinedAt { get; init; }

    /// <summary>Messages after this sequence are visible to the member: set when they join, raised when they clear the
    /// history for themselves.</summary>
    public required long VisibleAfter { get; set; }

    /// <summary>The highest sequence that the member has read on any device. It only grows.</summary>
    public long ReadUpTo { get; set; }

    /// <summary>Which new messages notify the member.</summary>
    public NotifyLevel Notify { get; set; }
}

/// <summary>One entry in a conversation. A deleted message keeps its place without text.</summary>
public sealed class Message
{
    public const int MaxTextLength = 4000;

    public required Guid Id { get; init; }

    public required Guid ConversationId { get; init; }

    /// <summary>Its place: 1, 2, 3 and so on in each conversation.</summary>
    public required long Sequence { get; init; }

    /// <summary>Missing once the author's account is deleted, and for messages of a webhook.</summary>
    public Guid? AuthorId { get; init; }

    /// <summary>The webhook that posted it; then there is no author.</summary>
    public Guid? WebhookId { get; init; }

    /// <summary>For <see cref="MessageKind.Huddle"/>: the huddle it tells about.</summary>
    public Guid? HuddleId { get; init; }

    /// <summary>Chosen by the author's client, the same when it repeats the request.</summary>
    public required Guid RequestId { get; init; }

    public MessageKind Kind { get; init; }

    /// <summary>Plain text; missing once deleted, and for a huddle.</summary>
    public string? Text { get; set; }

    public required DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? EditedAt { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>The <see cref="Conversation.Version"/> of its last change.</summary>
    public required long ChangedIn { get; set; }

    /// <summary>Grows only when the text or the files change, or the message is deleted: an edit names the revision it
    /// began from. Reactions and replies leave it.</summary>
    public long ContentRevision { get; set; } = 1;

    /// <summary>SHA-256 of what was sent: conversation, thread, text and files. A repeated send is compared with it, so a
    /// retry after an edit is still the same send. Missing for messages from before it was kept.</summary>
    public byte[]? RequestHash { get; init; }

    /// <summary>For a reply: the message of the conversation that the thread belongs to. Threads have one level, so it
    /// is never a reply itself.</summary>
    public Guid? ThreadId { get; init; }

    /// <summary>For a message of the conversation: its replies that are not deleted.</summary>
    public int Replies { get; set; }

    /// <summary>It mentions everybody in its channel (<c>@channel</c>): members who want mentions are notified.</summary>
    public bool MentionsAll { get; set; }

    public DateTimeOffset? LastReplyAt { get; set; }
}

/// <summary>An emoji that a member put on a message. A member puts each emoji once on a message.</summary>
/// <summary>A member whom a message mentions by login name, as its text is now. Kept so that the server can decide
/// whom to notify without reading texts.</summary>
public sealed class Mention
{
    public required Guid MessageId { get; init; }

    public required Guid UserId { get; init; }
}

public sealed class Reaction
{
    /// <summary>In UTF-16 code units: one emoji with its modifiers, such as a family or a flag.</summary>
    public const int MaxEmojiLength = 32;

    /// <summary>Different emoji on one message.</summary>
    public const int MaxKinds = 20;

    public required Guid MessageId { get; init; }

    public required Guid UserId { get; init; }

    public required string Emoji { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }
}

/// <summary>An address of a channel to which another program posts messages. Removing it takes its secret; the row
/// stays, so its messages keep showing its name.</summary>
public sealed class ChannelWebhook
{
    public const int MaxNameLength = 80;

    /// <summary>Of one channel.</summary>
    public const int MaxPerChannel = 10;

    public required Guid Id { get; init; }

    public required Guid ConversationId { get; init; }

    /// <summary>Shown as the author of its messages; owners rename it.</summary>
    public required string Name { get; set; }

    /// <summary>SHA-256 of its token; <c>null</c> once removed. Replacing the token replaces it: the old one stops at once.</summary>
    public byte[]? TokenHash { get; set; }

    /// <summary>The key that signed its token (see <c>Accounts.Secrets.CurrentKeyId</c>).</summary>
    public required string TokenKey { get; set; }

    /// <summary>The version of its picture (<see cref="WebhookPicture"/>), as for people; <c>null</c> without one.</summary>
    public string? PictureVersion { get; set; }

    /// <summary>The user who made it; <c>null</c> if an administrator did, or once the account is deleted.</summary>
    public Guid? CreatedBy { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Of its last message, written at most once a minute.</summary>
    public DateTimeOffset? LastUsedAt { get; set; }

    public DateTimeOffset? RemovedAt { get; set; }
}

/// <summary>The picture of a webhook, apart from its row as the pictures of people (<see cref="Picture"/>).</summary>
public sealed class WebhookPicture
{
    public required Guid WebhookId { get; init; }

    /// <summary><c>image/png</c> or <c>image/jpeg</c>, found out from the content.</summary>
    public required string Type { get; set; }

    public required byte[] Content { get; set; }
}
