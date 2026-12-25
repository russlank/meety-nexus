using Meety.Nexus.Server.Accounts;
using Meety.Nexus.Server.Storage;

namespace Meety.Nexus.Server.Messaging;

public enum ConversationOutcome
{
    Done,

    /// <summary>There is no such conversation, or the user is not in it: the same answer for both.</summary>
    NotFound,

    /// <summary>Only owners may do this.</summary>
    OwnersOnly,

    /// <summary>Not possible in a direct conversation.</summary>
    Direct,

    /// <summary>A user to add cannot be found, is disabled, or is the own user.</summary>
    UserNotFound,

    TooManyMembers,

    MessageNotFound,

    /// <summary>Only the author may change a message.</summary>
    NotTheAuthor,

    /// <summary>The request ID was used for another text.</summary>
    RequestIdReused,

    /// <summary>Threads have one level: a reply cannot have replies.</summary>
    NestedThread,

    /// <summary>The other person of a direct conversation was deleted: it can be read, not written in.</summary>
    PersonRemoved,

    /// <summary>The message has as many different emoji as it may have.</summary>
    TooManyReactions,

    /// <summary>Files are switched off, or their store cannot be used.</summary>
    FilesUnavailable,

    /// <summary>No such file in the conversation, or not one the user may see or send.</summary>
    AttachmentNotFound,

    /// <summary>The file was there, and its bytes are gone.</summary>
    AttachmentLost,

    /// <summary>More files than a message may have.</summary>
    TooManyAttachments,

    FileTooLarge,

    /// <summary>The files of the user would be more than their quota.</summary>
    QuotaExceeded,

    /// <summary>The file store is short of room.</summary>
    NoRoom,

    /// <summary>The installation does not accept this file; the reason comes with it.</summary>
    AttachmentRefused,

    /// <summary>A message would have neither text nor files.</summary>
    EmptyMessage,

    /// <summary>The message was changed since the revision that the edit began from.</summary>
    EditConflict,

    /// <summary>Another channel has this name.</summary>
    NameTaken,

    /// <summary>A channel cannot be without a name.</summary>
    NameRequired,

    /// <summary>The name breaks the rule of its kind of conversation.</summary>
    InvalidName,

    /// <summary>The channel is archived: it can be read, not written in.</summary>
    Archived,

    /// <summary>Only for channels.</summary>
    NotAChannel,

    /// <summary>The installation lets only administrators create channels.</summary>
    ChannelsByAdministrators,

    /// <summary>The installation lets only administrators make webhooks, or nobody.</summary>
    WebhooksByAdministrators,

    /// <summary>Webhooks are switched off.</summary>
    WebhooksOff,

    /// <summary>The channel has as many webhooks as it can have.</summary>
    TooManyWebhooks,

    /// <summary>No such webhook, or removed; its address is not known.</summary>
    WebhookNotFound,

    /// <summary>The webhook has posted as many messages as it may in a minute.</summary>
    WebhookBusy,
}

/// <summary>The program that posted a message, by an incoming webhook. <c>Removed</c>: the webhook was removed; its name
/// stays.</summary>
public sealed record AppView(Guid Id, string Name, bool Removed);

/// <summary>A message as a member sees it: without author once the account was deleted or when an app posted it, without text
/// once deleted. See the Client API for the fields.</summary>
public sealed record MessageView(
    Guid Id, long Sequence, Person? Author, MessageKind Kind, string? Text, DateTimeOffset CreatedAt, DateTimeOffset? EditedAt,
    DateTimeOffset? DeletedAt, long ChangedIn, Guid? ThreadId, int Replies, DateTimeOffset? LastReplyAt, long ContentRevision)
{
    /// <summary>Each emoji once, in the order in which it was first put on the message.</summary>
    public IReadOnlyList<ReactionView> Reactions { get; init; } = [];

    /// <summary>In the order in which they were uploaded; lost ones too.</summary>
    public IReadOnlyList<AttachmentView> Attachments { get; init; } = [];

    /// <summary>The webhook that posted it; then <c>Author</c> is <c>null</c>.</summary>
    public AppView? App { get; init; }
}

/// <summary>A file as members see it. <c>Available</c> is <c>false</c> once its bytes are lost: it is shown, not opened.</summary>
public sealed record AttachmentView(Guid Id, string Name, string ContentType, long Size, int? Width, int? Height, bool Available, bool? LocationRemoved = null);

/// <summary>An emoji on a message: how many put it there, whether the own user did, and the first of them.</summary>
public sealed record ReactionView(string Emoji, int Count, bool Mine, IReadOnlyList<Guid> Users);

public sealed record MemberView(Person Person, MemberRole Role, DateTimeOffset JoinedAt);

/// <summary>What only a channel has: who finds it, its topic, whether it is archived, whether new users join it.</summary>
public sealed record ChannelFacts(ChannelVisibility Visibility, string? Topic, DateTimeOffset? ArchivedAt, bool JoinsNewUsers)
{
    /// <returns><c>null</c> for conversations that are no channels.</returns>
    public static ChannelFacts? Of(Conversation conversation)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        return conversation.Visibility is { } visibility
            ? new ChannelFacts(visibility, conversation.Topic, conversation.ArchivedAt, conversation.JoinsNewUsers)
            : null;
    }
}

/// <summary>A channel as anybody who may find it sees it: never its messages.</summary>
public sealed record ChannelView(Guid Id, string Name, ChannelFacts Facts, int Members, bool Joined);

/// <summary>A line in the list of conversations: up to three others to name it, the newest visible message, and the unread
/// messages of others (at most <see cref="Conversations.UnreadCap"/>).</summary>
public sealed record ConversationSummary(
    Guid Id, ConversationKind Kind, string? Name, IReadOnlyList<Person> Others, int Members, MemberRole Role, MessageView? Last,
    int Unread, long ReadUpTo, long Version, DateTimeOffset ActiveAt, ChannelFacts? Channel, NotifyLevel Notify);

/// <summary>A conversation with all members, as the own user sees it.</summary>
public sealed record ConversationDetails(
    Guid Id, ConversationKind Kind, string? Name, HistoryRule History, MemberRole Role, IReadOnlyList<MemberView> Members,
    long VisibleAfter, long ReadUpTo, long LastSequence, long Version, DateTimeOffset CreatedAt, ChannelFacts? Channel,
    NotifyLevel Notify);

/// <summary>A page of history, oldest first. <c>Complete</c>: there is nothing older. <c>Position</c>: where the changes begin
/// that came after the page. For replies, <c>Root</c> is the message of the thread as it is now; it is in no page.</summary>
public sealed record MessagePage(IReadOnlyList<MessageView> Messages, bool Complete, MessagePosition Position, MessageView? Root = null);

/// <summary>What changed after a position, in the order of the changes: messages of the conversation and replies alike, deleted
/// ones as deleted. <c>HasMore</c>: ask again from <c>Position</c>. <c>Reset</c>: the view is another one now; drop the
/// messages and read the newest page again. <c>VisibleAfter</c>: the floor of the view.</summary>
public sealed record ChangePage(IReadOnlyList<MessageView> Messages, MessagePosition Position, bool HasMore, bool Reset, long VisibleAfter);
