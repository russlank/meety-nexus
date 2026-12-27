using Meety.Nexus.Server.Accounts;
using Meety.Nexus.Server.Hosting;
using Meety.Nexus.Server.Messaging;
using Meety.Nexus.Server.Storage;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Meety.Nexus.Server.ClientApi;

/// <summary>Why a change of a conversation, its messages or files did not happen, as problems.</summary>
internal static class ConversationProblems
{
    /// <summary>The refusal is why the installation does not accept a file, with <see cref="ConversationOutcome.AttachmentRefused"/>.</summary>
    public static ProblemHttpResult Refused(ConversationOutcome outcome, string? refusal = null) => outcome switch
    {
        ConversationOutcome.NotFound => NotFound(),
        ConversationOutcome.OwnersOnly => Conflict(Problems.OwnersOnly, "Only owners of the conversation can do this, and the last owner stays one."),
        ConversationOutcome.Direct => Conflict(Problems.DirectConversation, "A direct conversation has always the same two members and no name."),
        ConversationOutcome.UserNotFound => Problems.Create(StatusCodes.Status404NotFound, Problems.UserNotFound, "There is no such user."),
        ConversationOutcome.TooManyMembers => Conflict(Problems.TooManyMembers, "The conversation would have too many members."),
        ConversationOutcome.MessageNotFound => Problems.Create(StatusCodes.Status404NotFound, Problems.MessageNotFound, "There is no such message."),
        ConversationOutcome.NotTheAuthor => Conflict(Problems.NotTheAuthor, "Only its author can change a message."),
        ConversationOutcome.RequestIdReused => Conflict(Problems.RequestIdReused, "This request ID was used for another message."),
        ConversationOutcome.NestedThread => Conflict(Problems.NestedThread, "Threads have one level: reply to the message of the conversation."),
        ConversationOutcome.PersonRemoved => Conflict(Problems.PersonRemoved, "The other person was removed: the conversation can be read, not written in."),
        ConversationOutcome.TooManyReactions => Conflict(Problems.TooManyReactions, $"A message has at most {Reaction.MaxKinds} different emoji."),
        ConversationOutcome.FilesUnavailable => Problems.Create(StatusCodes.Status503ServiceUnavailable, Problems.FilesUnavailable, "Files are unavailable at the moment."),
        ConversationOutcome.AttachmentNotFound => Problems.Create(StatusCodes.Status404NotFound, Problems.AttachmentNotFound, "There is no such file, or it was sent already."),
        ConversationOutcome.AttachmentLost => Problems.Create(StatusCodes.Status410Gone, Problems.AttachmentLost, "The file is not available any more."),
        ConversationOutcome.TooManyAttachments => Conflict(Problems.TooManyAttachments, "The message has too many files."),
        ConversationOutcome.FileTooLarge => Problems.Create(StatusCodes.Status413PayloadTooLarge, Problems.FileTooLarge, "The file is too large."),
        ConversationOutcome.QuotaExceeded => Conflict(Problems.QuotaExceeded, "Your files would take more room than you have."),
        ConversationOutcome.NoRoom => Problems.Create(StatusCodes.Status507InsufficientStorage, Problems.StorageFull, "The server has no room for the file."),
        ConversationOutcome.EmptyMessage => Problems.Create(StatusCodes.Status400BadRequest, Problems.InvalidMessage, "A message needs a text or files."),
        ConversationOutcome.Archived => Conflict(Problems.ChannelArchived, "The channel is archived: it can be read, not written in."),
        ConversationOutcome.NameTaken => Conflict(Problems.ChannelNameTaken, "Another channel has this name."),
        ConversationOutcome.NameRequired => Problems.Create(StatusCodes.Status400BadRequest, Problems.InvalidConversation, "A channel needs a name."),
        ConversationOutcome.InvalidName => InvalidName(),
        ConversationOutcome.NotAChannel => Conflict(Problems.NotAChannel, "Only channels have this."),
        ConversationOutcome.ChannelsByAdministrators => Problems.Create(StatusCodes.Status403Forbidden, Problems.ChannelsByAdministrators, "Administrators create the channels here."),
        ConversationOutcome.WebhooksByAdministrators => Problems.Create(StatusCodes.Status403Forbidden, Problems.WebhooksByAdministrators, "Administrators make the webhooks here."),
        ConversationOutcome.WebhooksOff => Problems.Create(StatusCodes.Status403Forbidden, Problems.WebhooksOff, "Webhooks are switched off."),
        ConversationOutcome.TooManyWebhooks => Conflict(Problems.TooManyWebhooks, $"A channel has at most {ChannelWebhook.MaxPerChannel} webhooks."),
        ConversationOutcome.WebhookNotFound => Problems.Create(StatusCodes.Status404NotFound, Problems.WebhookNotFound, "There is no such webhook."),
        ConversationOutcome.InvalidPicture => Problems.Create(StatusCodes.Status400BadRequest, Problems.InvalidPicture,
            $"Send a PNG or JPEG picture with at most {PictureService.MaxBytes / 1024} KiB and {PictureFormat.MaxSide} x {PictureFormat.MaxSide} points."),
        ConversationOutcome.WebhookBusy => Problems.Create(StatusCodes.Status429TooManyRequests, Problems.TooManyRequests, "This webhook has posted enough for a minute."),
        ConversationOutcome.AttachmentRefused => Problems.Create(StatusCodes.Status422UnprocessableEntity, Problems.AttachmentRefused, refusal ?? "The file is not accepted."),
        _ => throw new ArgumentOutOfRangeException(nameof(outcome)),
    };

    public static ProblemHttpResult InvalidName() => Problems.Create(StatusCodes.Status400BadRequest, Problems.InvalidName,
        $"A group name has 1 to {User.MaxNameLength} visible characters, a channel name 1 to {Conversation.MaxNameLength}.");

    public static ProblemHttpResult NotFound() =>
        Problems.Create(StatusCodes.Status404NotFound, Problems.ConversationNotFound, "There is no such conversation, or you are not in it.");

    public static ProblemHttpResult Conflict(string type, string detail) => Problems.Create(StatusCodes.Status409Conflict, type, detail);
}
