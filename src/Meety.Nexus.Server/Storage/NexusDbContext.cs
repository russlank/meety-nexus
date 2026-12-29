using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Meety.Nexus.Server.Storage;

public sealed partial class NexusDbContext(DbContextOptions<NexusDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    private const int MaxWordLength = 16;

    public DbSet<Instance> Instances => Set<Instance>();

    public DbSet<InstallationSettings> InstallationSettings => Set<InstallationSettings>();

    public DbSet<User> Users => Set<User>();

    public DbSet<Device> Devices => Set<Device>();

    public DbSet<EnrolmentCode> Codes => Set<EnrolmentCode>();

    public DbSet<EmailCode> EmailCodes => Set<EmailCode>();

    public DbSet<Invitation> Invitations => Set<Invitation>();

    public DbSet<Conversation> Conversations => Set<Conversation>();

    public DbSet<ConversationMember> ConversationMembers => Set<ConversationMember>();

    public DbSet<Message> Messages => Set<Message>();

    public DbSet<Reaction> Reactions => Set<Reaction>();

    public DbSet<Mention> Mentions => Set<Mention>();

    public DbSet<LinkPreview> LinkPreviews => Set<LinkPreview>();

    public DbSet<LinkPreviewImage> LinkPreviewImages => Set<LinkPreviewImage>();

    public DbSet<MessageLink> MessageLinks => Set<MessageLink>();

    public DbSet<ChannelWebhook> ChannelWebhooks => Set<ChannelWebhook>();

    public DbSet<Huddle> Huddles => Set<Huddle>();

    public DbSet<HuddlePerson> HuddlePeople => Set<HuddlePerson>();

    public DbSet<HuddleGuestLink> HuddleGuestLinks => Set<HuddleGuestLink>();

    public DbSet<Attachment> Attachments => Set<Attachment>();

    public DbSet<FileStoreIdentity> FileStoreIdentities => Set<FileStoreIdentity>();

    public DbSet<FileSweep> FileSweeps => Set<FileSweep>();

    public DbSet<Picture> Pictures => Set<Picture>();

    public DbSet<WebhookPicture> WebhookPictures => Set<WebhookPicture>();

    public DbSet<DirectoryEntry> Directory => Set<DirectoryEntry>();

    public DbSet<UserSetting> UserSettings => Set<UserSetting>();

    public DbSet<Call> Calls => Set<Call>();

    public DbSet<MeetingEnd> MeetingEnds => Set<MeetingEnd>();

    public DbSet<ActiveCall> ActiveCalls => Set<ActiveCall>();

    public DbSet<RingingReport> RingingReports => Set<RingingReport>();

    public DbSet<NotificationBinding> NotificationBindings => Set<NotificationBinding>();

    public DbSet<StartRequest> StartRequests => Set<StartRequest>();

    public DbSet<Administrator> Administrators => Set<Administrator>();

    public DbSet<AdminSession> AdminSessions => Set<AdminSession>();

    public DbSet<AuditRecord> AuditRecords => Set<AuditRecord>();

    /// <summary>The framework keeps its keys here, so that a backup contains all that is needed.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<Instance>(instance =>
        {
            instance.ToTable("instance", table => table.HasCheckConstraint("ck_instance_one_row", "id = 1"));
            instance.Property(row => row.Id).ValueGeneratedNever();
        });

        modelBuilder.Entity<InstallationSettings>(settings =>
        {
            settings.ToTable("installation_settings", table => table.HasCheckConstraint("ck_installation_settings_one_row", "id = 1"));
            settings.Property(row => row.Id).ValueGeneratedNever();
            settings.Property(row => row.NewUsersRemovePhotoLocation).HasDefaultValue(true);
            settings.Property(row => row.LinkPreviews).HasDefaultValue(true);
            settings.HasData(new InstallationSettings());
        });

        modelBuilder.Entity<User>(user =>
        {
            user.ToTable("users");
            user.Property(row => row.Id).ValueGeneratedNever();
            user.Property(row => row.LoginName).HasMaxLength(User.MaxNameLength);
            user.Property(row => row.LoginKey).HasMaxLength(User.MaxNameLength);
            user.Property(row => row.DisplayName).HasMaxLength(User.MaxNameLength);
            user.Property(row => row.Email).HasMaxLength(User.MaxEmailLength);
            user.Property(row => row.EmailKey).HasMaxLength(User.MaxEmailLength);
            user.Property(row => row.ShowsPresence).HasDefaultValue(true);
            user.Property(row => row.RemovesPhotoLocation).HasDefaultValue(true);
            user.Property(row => row.LinkPreviews).HasDefaultValue(true);
            user.Property(row => row.NotifiesMessages).HasDefaultValue(true);
            user.Property(row => row.Picture).HasMaxLength(Picture.MaxVersionLength);

            // A deleted account is found, listed, called and signed in as nobody. Only what shows the messages and members of
            // conversations reads it, with IgnoreQueryFilters.
            user.HasQueryFilter(row => row.RemovedAt == null);
            user.HasIndex(row => row.LoginKey).IsUnique();
            user.HasIndex(row => row.EmailKey).IsUnique();
        });

        modelBuilder.Entity<UserSetting>(setting =>
        {
            setting.ToTable("user_settings");
            setting.HasKey(row => new { row.UserId, row.Key });
            setting.Property(row => row.Key).HasMaxLength(UserSetting.MaxKeyLength);
            setting.Property(row => row.Value).HasMaxLength(UserSetting.MaxValueLength);
            setting.HasOne<User>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DirectoryEntry>(entry =>
        {
            entry.ToTable("directory");
            entry.HasKey(row => new { row.OwnerId, row.UserId });
            entry.HasOne<User>().WithMany().HasForeignKey(row => row.OwnerId).OnDelete(DeleteBehavior.Cascade);
            entry.HasOne<User>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Device>(device =>
        {
            device.ToTable("devices");
            device.Property(row => row.Id).ValueGeneratedNever();
            device.Property(row => row.Name).HasMaxLength(Device.MaxNameLength);
            device.HasIndex(row => row.TokenHash).IsUnique();
            device.Property(row => row.TokenKey).HasMaxLength(16);
            device.HasOne<User>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EnrolmentCode>(code =>
        {
            code.ToTable("codes");
            code.HasKey(row => row.UserId);
            code.Property(row => row.UserId).ValueGeneratedNever();
            code.HasIndex(row => row.CodeHash).IsUnique();
            code.HasOne<User>().WithOne().HasForeignKey<EnrolmentCode>(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EmailCode>(code =>
        {
            code.ToTable("email_codes");
            code.HasKey(row => row.CodeHash);
            code.Property(row => row.Purpose).HasConversion(Word<EmailCodePurpose>()).HasMaxLength(MaxWordLength);
            code.Property(row => row.Email).HasMaxLength(User.MaxEmailLength);
            code.HasOne<User>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Invitation>(invitation =>
        {
            invitation.ToTable("invitations");
            invitation.Property(row => row.Id).ValueGeneratedNever();
            invitation.HasIndex(row => row.CodeHash).IsUnique();
            invitation.HasIndex(row => row.CreatedAt);
            invitation.Property(row => row.Email).HasMaxLength(User.MaxEmailLength);
            invitation.Property(row => row.Note).HasMaxLength(Invitation.MaxNoteLength);
            invitation.HasOne<User>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Conversation>(conversation =>
        {
            conversation.ToTable("conversations", table =>
            {
                table.HasCheckConstraint("ck_conversations_kind", "kind IN ('direct', 'group', 'channel')");
                table.HasCheckConstraint("ck_conversations_history", "history IN ('joined', 'all')");
                table.HasCheckConstraint("ck_conversations_direct_pair", "(kind = 'direct') = (pair_key IS NOT NULL) AND (kind <> 'direct' OR name IS NULL)");
                table.HasCheckConstraint("ck_conversations_visibility", "visibility IS NULL OR visibility IN ('public', 'private')");
                table.HasCheckConstraint("ck_conversations_channel",
                    "(kind = 'channel') = (visibility IS NOT NULL) AND (kind = 'channel') = (name_key IS NOT NULL) "
                    + "AND (kind <> 'channel' OR name IS NOT NULL) "
                    + "AND (kind = 'channel' OR (topic IS NULL AND archived_at IS NULL AND NOT joins_new_users))");
            });
            conversation.Property(row => row.Id).ValueGeneratedNever();
            conversation.Property(row => row.Kind).HasConversion(Word<ConversationKind>()).HasMaxLength(MaxWordLength);
            conversation.Property(row => row.History).HasConversion(Word<HistoryRule>()).HasMaxLength(MaxWordLength);
            conversation.Property(row => row.Name).HasMaxLength(Conversation.MaxNameLength);
            conversation.Property(row => row.PairKey).HasMaxLength(73);
            conversation.HasIndex(row => row.PairKey).IsUnique();
            conversation.Property(row => row.NameKey).HasMaxLength(Conversation.MaxNameLength);
            conversation.HasIndex(row => row.NameKey).IsUnique();
            conversation.Property(row => row.Visibility).HasConversion(Word<ChannelVisibility>()).HasMaxLength(MaxWordLength);
            conversation.Property(row => row.Topic).HasMaxLength(Conversation.MaxTopicLength);
        });

        modelBuilder.Entity<ConversationMember>(member =>
        {
            member.ToTable("conversation_members", table =>
            {
                table.HasCheckConstraint("ck_conversation_members_role", "role IN ('member', 'owner')");
                table.HasCheckConstraint("ck_conversation_members_notify", "notify IN ('all', 'mentions', 'nothing')");
            });
            member.HasKey(row => new { row.ConversationId, row.UserId });
            member.Property(row => row.Role).HasConversion(Word<MemberRole>()).HasMaxLength(MaxWordLength);
            member.Property(row => row.Notify).HasConversion(Word<NotifyLevel>()).HasMaxLength(MaxWordLength).HasDefaultValue(NotifyLevel.All);
            member.HasIndex(row => row.UserId);
            member.HasOne<Conversation>().WithMany().HasForeignKey(row => row.ConversationId).OnDelete(DeleteBehavior.Cascade);
            member.HasOne<User>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Message>(message =>
        {
            message.ToTable("messages", table =>
            {
                table.HasCheckConstraint("ck_messages_kind", "kind IN ('text', 'huddle')");
                table.HasCheckConstraint("ck_messages_text_until_deleted", "kind <> 'text' OR (deleted_at IS NULL) = (text IS NOT NULL)");
                table.HasCheckConstraint(
                    "ck_messages_huddle",
                    "(kind = 'huddle') = (huddle_id IS NOT NULL) AND (kind <> 'huddle' OR (text IS NULL AND author_id IS NULL AND webhook_id IS NULL AND thread_id IS NULL))");
                table.HasCheckConstraint("ck_messages_sequence", "sequence > 0");
                table.HasCheckConstraint("ck_messages_thread", "thread_id IS NULL OR (thread_id <> id AND replies = 0)");
                table.HasCheckConstraint("ck_messages_replies", "replies >= 0");
                table.HasCheckConstraint("ck_messages_author_or_webhook", "author_id IS NULL OR webhook_id IS NULL");
            });
            message.Property(row => row.Id).ValueGeneratedNever();
            message.Property(row => row.Kind).HasConversion(Word<MessageKind>()).HasMaxLength(MaxWordLength);
            message.Property(row => row.Text).HasMaxLength(Message.MaxTextLength);
            message.Property(row => row.ContentRevision).HasDefaultValue(1L);
            message.Property(row => row.RequestHash).HasMaxLength(32);
            message.HasIndex(row => new { row.ConversationId, row.Sequence }).IsUnique();
            message.HasIndex(row => new { row.ConversationId, row.ChangedIn });
            message.HasIndex(row => new { row.AuthorId, row.RequestId }).IsUnique();
            message.HasIndex(row => new { row.WebhookId, row.RequestId }).IsUnique();
            message.HasIndex(row => new { row.ThreadId, row.Sequence });
            message.HasOne<Message>().WithMany().HasForeignKey(row => row.ThreadId).OnDelete(DeleteBehavior.Cascade);
            message.HasOne<Conversation>().WithMany().HasForeignKey(row => row.ConversationId).OnDelete(DeleteBehavior.Cascade);
            message.HasOne<User>().WithMany().HasForeignKey(row => row.AuthorId).OnDelete(DeleteBehavior.SetNull);
            message.HasOne<ChannelWebhook>().WithMany().HasForeignKey(row => row.WebhookId).OnDelete(DeleteBehavior.NoAction); // Checked at the end: a channel takes both.
            message.HasIndex(row => row.HuddleId).IsUnique().HasFilter("huddle_id IS NOT NULL");
            message.HasOne<Huddle>().WithMany().HasForeignKey(row => row.HuddleId).OnDelete(DeleteBehavior.NoAction); // As for webhooks.
        });

        modelBuilder.Entity<Huddle>(huddle =>
        {
            const string Open = "state IN ('starting', 'running')";
            huddle.ToTable("huddles", table =>
            {
                table.HasCheckConstraint("ck_huddles_state", $"{Open} OR state IN ('ended', 'failed')");
                table.HasCheckConstraint("ck_huddles_open_until_ended", $"({Open}) = (ended_at IS NULL)");
                table.HasCheckConstraint("ck_huddles_deadline", "deadline IS NOT NULL OR state <> 'starting'");
                table.HasCheckConstraint("ck_huddles_occurrence_only_while_running", "meeting_occurrence IS NULL OR state = 'running'");
                table.HasCheckConstraint("ck_huddles_ready", "ready_at IS NOT NULL OR state IN ('starting', 'failed')");
                table.HasCheckConstraint(
                    "ck_huddles_end_reason", "(end_reason IS NOT NULL) = (state = 'ended') AND (end_reason IS NULL OR end_reason IN ('empty', 'ended', 'timelimit', 'closed', 'other'))");
                table.HasCheckConstraint("ck_huddles_failure", "(failure IS NOT NULL) = (state = 'failed') AND (failure IS NULL OR failure IN ('nofreemeeting', 'unavailable'))");
                table.HasCheckConstraint("ck_huddles_people", "people >= 0");
                table.HasCheckConstraint("ck_huddles_guests", "guests >= 0");
            });
            huddle.Property(row => row.Id).ValueGeneratedNever();
            huddle.Property(row => row.State).HasConversion(Word<HuddleState>()).HasMaxLength(MaxWordLength);
            huddle.Property(row => row.EndReason).HasConversion(Word<HuddleEndReason>()).HasMaxLength(MaxWordLength);
            huddle.Property(row => row.Failure).HasConversion(Word<CallFailure>()).HasMaxLength(MaxWordLength);
            huddle.Property(row => row.MeetingOccurrence).HasMaxLength(200);
            // One running huddle per conversation: the database decides between two that start at once.
            huddle.HasIndex(row => row.ConversationId).IsUnique().HasFilter($"{Open}").HasDatabaseName("ix_huddles_one_open");
            huddle.HasIndex(row => row.State).HasFilter($"{Open}");
            huddle.HasOne<Conversation>().WithMany().HasForeignKey(row => row.ConversationId).OnDelete(DeleteBehavior.Cascade);
            huddle.HasOne<User>().WithMany().HasForeignKey(row => row.StartedBy).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<HuddlePerson>(person =>
        {
            person.ToTable("huddle_people");
            person.HasKey(row => new { row.HuddleId, row.UserId });
            person.Property(row => row.Participant).HasMaxLength(200);
            person.HasIndex(row => row.UserId);
            person.HasOne<Huddle>().WithMany().HasForeignKey(row => row.HuddleId).OnDelete(DeleteBehavior.Cascade);
            person.HasOne<User>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<HuddleGuestLink>(link =>
        {
            link.ToTable("huddle_guest_links");
            link.Property(row => row.Id).ValueGeneratedNever();
            link.Property(row => row.TokenHash).HasMaxLength(32);
            link.HasIndex(row => row.TokenHash).IsUnique();
            link.HasIndex(row => row.HuddleId);
            link.HasOne<Huddle>().WithMany().HasForeignKey(row => row.HuddleId).OnDelete(DeleteBehavior.Cascade);
            link.HasOne<User>().WithMany().HasForeignKey(row => row.CreatedBy).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ChannelWebhook>(webhook =>
        {
            webhook.ToTable("channel_webhooks", table =>
                table.HasCheckConstraint("ck_channel_webhooks_secret_until_removed", "(removed_at IS NULL) = (token_hash IS NOT NULL)"));
            webhook.Property(row => row.Id).ValueGeneratedNever();
            webhook.Property(row => row.Name).HasMaxLength(ChannelWebhook.MaxNameLength);
            webhook.Property(row => row.TokenHash).HasMaxLength(32);
            webhook.Property(row => row.TokenKey).HasMaxLength(16);
            webhook.Property(row => row.PictureVersion).HasMaxLength(Picture.MaxVersionLength);
            webhook.HasIndex(row => row.TokenHash).IsUnique();
            webhook.HasIndex(row => row.ConversationId);
            webhook.HasOne<Conversation>().WithMany().HasForeignKey(row => row.ConversationId).OnDelete(DeleteBehavior.Cascade);
            webhook.HasOne<User>().WithMany().HasForeignKey(row => row.CreatedBy).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Mention>(mention =>
        {
            mention.ToTable("message_mentions");
            mention.HasKey(row => new { row.MessageId, row.UserId });
            mention.HasIndex(row => row.UserId);
            mention.HasOne<Message>().WithMany().HasForeignKey(row => row.MessageId).OnDelete(DeleteBehavior.Cascade);
            mention.HasOne<User>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LinkPreview>(preview =>
        {
            preview.ToTable("link_previews", table =>
                table.HasCheckConstraint("ck_link_previews_state", "state IN ('pending', 'ready', 'empty', 'failed')"));
            preview.Property(row => row.Id).ValueGeneratedNever();
            preview.Property(row => row.Url).HasMaxLength(LinkPreview.MaxUrlLength);
            preview.Property(row => row.UrlHash).HasMaxLength(32);
            preview.Property(row => row.State).HasConversion(Word<LinkPreviewState>()).HasMaxLength(MaxWordLength);
            preview.Property(row => row.Site).HasMaxLength(LinkPreview.MaxSiteLength);
            preview.Property(row => row.Title).HasMaxLength(LinkPreview.MaxTitleLength);
            preview.Property(row => row.Description).HasMaxLength(LinkPreview.MaxDescriptionLength);
            preview.Property(row => row.ImageType).HasMaxLength(LinkPreview.MaxImageTypeLength);
            preview.HasIndex(row => row.UrlHash).IsUnique();
            preview.HasIndex(row => new { row.State, row.CreatedAt });
        });

        modelBuilder.Entity<LinkPreviewImage>(image =>
        {
            image.ToTable("link_preview_images");
            image.HasKey(row => row.PreviewId);
            image.HasOne<LinkPreview>().WithOne().HasForeignKey<LinkPreviewImage>(row => row.PreviewId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MessageLink>(link =>
        {
            link.ToTable("message_links");
            link.HasKey(row => new { row.MessageId, row.Position });
            link.HasIndex(row => row.PreviewId);
            link.HasOne<Message>().WithMany().HasForeignKey(row => row.MessageId).OnDelete(DeleteBehavior.Cascade);
            link.HasOne<LinkPreview>().WithMany().HasForeignKey(row => row.PreviewId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Reaction>(reaction =>
        {
            reaction.ToTable("reactions");
            reaction.HasKey(row => new { row.MessageId, row.UserId, row.Emoji });
            reaction.Property(row => row.Emoji).HasMaxLength(Reaction.MaxEmojiLength);
            reaction.HasOne<Message>().WithMany().HasForeignKey(row => row.MessageId).OnDelete(DeleteBehavior.Cascade);
            reaction.HasOne<User>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Attachment>(attachment =>
        {
            attachment.ToTable("attachments", table =>
            {
                table.HasCheckConstraint("ck_attachments_state", "state IN ('uploading', 'ready', 'deleting', 'lost')");
                table.HasCheckConstraint("ck_attachments_size", "size >= 0");
                table.HasCheckConstraint("ck_attachments_sent", "message_id IS NULL OR attached_at IS NOT NULL");
                table.HasCheckConstraint("ck_attachments_key", "(key_id IS NULL) = (wrapped_key IS NULL)");
            });
            attachment.Property(row => row.Id).ValueGeneratedNever();
            attachment.Property(row => row.State).HasConversion(Word<AttachmentState>()).HasMaxLength(MaxWordLength);
            attachment.Property(row => row.Name).HasMaxLength(Attachment.MaxNameLength);
            attachment.Property(row => row.ContentType).HasMaxLength(Attachment.MaxContentTypeLength);
            attachment.Property(row => row.TextLanguage).HasMaxLength(Messaging.TextFiles.MaxLanguageLength);
            attachment.Property(row => row.StorageKey).HasMaxLength(Attachment.MaxStorageKeyLength);
            attachment.Property(row => row.KeyId).HasMaxLength(MaxWordLength);
            attachment.HasIndex(row => row.StorageKey).IsUnique();
            attachment.HasIndex(row => row.MessageId);
            attachment.HasIndex(row => row.ConversationId);
            attachment.HasIndex(row => row.UploaderId).IncludeProperties(row => new { row.Size, row.State });

            // What housekeeping looks for: not ready, or not (or no longer) sent.
            attachment.HasIndex(row => row.StateSince).HasDatabaseName("ix_attachments_housekeeping")
                .HasFilter("state <> 'ready' OR message_id IS NULL OR conversation_id IS NULL");

            // What verification looks at next: the files whose bytes were confirmed longest ago.
            attachment.HasIndex(row => row.VerifiedAt).HasDatabaseName("ix_attachments_verification")
                .HasFilter("state IN ('ready', 'lost')");

            // Deleting the message, the conversation or the account leaves the row to housekeeping, which removes the bytes.
            attachment.HasOne<Message>().WithMany().HasForeignKey(row => row.MessageId).OnDelete(DeleteBehavior.SetNull);
            attachment.HasOne<Conversation>().WithMany().HasForeignKey(row => row.ConversationId).OnDelete(DeleteBehavior.SetNull);
            attachment.HasOne<User>().WithMany().HasForeignKey(row => row.UploaderId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<FileStoreIdentity>(identity =>
        {
            identity.ToTable("file_store", table => table.HasCheckConstraint("ck_file_store_one_row", "id = 1"));
            identity.Property(row => row.Id).ValueGeneratedNever();
        });

        modelBuilder.Entity<FileSweep>(sweep =>
        {
            sweep.ToTable("file_sweep", table => table.HasCheckConstraint("ck_file_sweep_one_row", "id = 1"));
            sweep.Property(row => row.Id).ValueGeneratedNever();
            sweep.HasData(new FileSweep());
        });

        modelBuilder.Entity<Picture>(picture =>
        {
            picture.ToTable("pictures");
            picture.HasKey(row => row.UserId);
            picture.Property(row => row.UserId).ValueGeneratedNever();
            picture.Property(row => row.Type).HasMaxLength(MaxWordLength);
            picture.HasOne<User>().WithOne().HasForeignKey<Picture>(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WebhookPicture>(picture =>
        {
            picture.ToTable("webhook_pictures");
            picture.HasKey(row => row.WebhookId);
            picture.Property(row => row.WebhookId).ValueGeneratedNever();
            picture.Property(row => row.Type).HasMaxLength(MaxWordLength);
            picture.HasOne<ChannelWebhook>().WithOne().HasForeignKey<WebhookPicture>(row => row.WebhookId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Call>(call =>
        {
            const string Open = "state IN ('connecting', 'notified', 'ringing', 'provisioning', 'ready')";
            call.ToTable("calls", table =>
            {
                table.HasCheckConstraint("ck_calls_state", $"{Open} OR state IN ('busy', 'unavailable', 'missed', 'declined', 'cancelled', 'failed', 'ended')");
                table.HasCheckConstraint("ck_calls_type", "type IN ('audio', 'video')");
                table.HasCheckConstraint("ck_calls_two_people", "caller_id <> recipient_id");
                table.HasCheckConstraint("ck_calls_open_with_both", $"NOT ({Open}) OR (caller_id IS NOT NULL AND recipient_id IS NOT NULL)");
                // A ready call has no deadline if the operator has switched the time limit off.
                table.HasCheckConstraint(
                    "ck_calls_open_until_deadline",
                    $"(deadline IS NULL OR {Open}) AND (deadline IS NOT NULL OR state IN ('ready') OR NOT ({Open})) AND ({Open}) = (ended_at IS NULL)");
                table.HasCheckConstraint(
                    "ck_calls_presence_only_while_ready",
                    "state = 'ready' OR (NOT caller_joined AND NOT recipient_joined AND caller_absent_since IS NULL AND recipient_absent_since IS NULL"
                    + " AND caller_participant IS NULL AND recipient_participant IS NULL)");
                table.HasCheckConstraint("ck_calls_occurrence_only_while_ready", "meeting_occurrence IS NULL OR state = 'ready'");
                table.HasCheckConstraint("ck_calls_failure", "failure IS NULL OR (state = 'failed' AND failure IN ('nofreemeeting', 'unavailable'))");
                table.HasCheckConstraint("ck_calls_end_reason", "end_reason IS NULL OR (state = 'ended' AND end_reason IN ('hungup', 'meetingover', 'timelimit', 'absent', 'other'))");
            });
            call.Property(row => row.Id).ValueGeneratedNever();
            call.Property(row => row.State).HasConversion(Word<CallState>()).HasMaxLength(MaxWordLength);
            call.Property(row => row.Type).HasConversion(Word<CallType>()).HasMaxLength(MaxWordLength);
            call.Property(row => row.Failure).HasConversion(Word<CallFailure>()).HasMaxLength(MaxWordLength);
            call.Property(row => row.EndReason).HasConversion(Word<CallEndReason>()).HasMaxLength(MaxWordLength);
            call.Property(row => row.MeetingOccurrence).HasMaxLength(200);
            call.Property(row => row.CallerParticipant).HasMaxLength(200);
            call.Property(row => row.RecipientParticipant).HasMaxLength(200);
            call.HasIndex(row => row.Deadline).HasFilter("deadline IS NOT NULL");
            // For the wakes about missed calls, which look at the last minutes every second.
            call.HasIndex(row => row.EndedAt).HasFilter("ended_at IS NOT NULL");
            call.HasOne<User>().WithMany().HasForeignKey(row => row.CallerId).OnDelete(DeleteBehavior.SetNull);
            call.HasOne<User>().WithMany().HasForeignKey(row => row.RecipientId).OnDelete(DeleteBehavior.SetNull);
            call.HasOne<Device>().WithMany().HasForeignKey(row => row.CallingDeviceId).OnDelete(DeleteBehavior.SetNull);
            call.HasOne<Device>().WithMany().HasForeignKey(row => row.AcceptingDeviceId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<MeetingEnd>(end =>
        {
            end.ToTable("meeting_ends");
            end.Property(row => row.Id).ValueGeneratedNever();
            end.Property(row => row.Reference).HasMaxLength(200);
            end.Property(row => row.Occurrence).HasMaxLength(200);
            end.HasIndex(row => row.NextAttemptAt);
        });

        modelBuilder.Entity<ActiveCall>(active =>
        {
            active.ToTable("active_calls");
            active.HasKey(row => row.UserId);
            active.Property(row => row.UserId).ValueGeneratedNever();
            active.HasOne<User>().WithOne().HasForeignKey<ActiveCall>(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
            active.HasOne<Call>().WithMany().HasForeignKey(row => row.CallId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RingingReport>(report =>
        {
            report.ToTable("ringing_reports");
            report.HasKey(row => new { row.CallId, row.DeviceId });
            report.HasOne<Call>().WithMany().HasForeignKey(row => row.CallId).OnDelete(DeleteBehavior.Cascade);
            report.HasOne<Device>().WithMany().HasForeignKey(row => row.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<NotificationBinding>(binding =>
        {
            binding.ToTable("notification_bindings");
            binding.Property(row => row.Id).ValueGeneratedNever();
            binding.Property(row => row.Provider).HasMaxLength(NotificationBinding.MaxProviderLength);
            binding.Property(row => row.Registration).HasMaxLength(NotificationBinding.MaxRegistrationLength);
            binding.HasIndex(row => new { row.DeviceId, row.Provider }).IsUnique();
            binding.HasIndex(row => new { row.Provider, row.Fingerprint }).IsUnique();
            binding.HasOne<Device>().WithMany().HasForeignKey(row => row.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StartRequest>(request =>
        {
            request.ToTable("start_requests");
            request.HasKey(row => new { row.DeviceId, row.RequestId });
            request.Property(row => row.Type).HasConversion(Word<CallType>()).HasMaxLength(MaxWordLength);
            request.HasOne<Device>().WithMany().HasForeignKey(row => row.DeviceId).OnDelete(DeleteBehavior.Cascade);
            request.HasOne<Call>().WithMany().HasForeignKey(row => row.CallId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Administrator>(administrator =>
        {
            administrator.ToTable("administrators", table =>
                table.HasCheckConstraint("ck_administrators_setup", "(setup_code_hash IS NULL) = (setup_expires_at IS NULL)"));
            administrator.Property(row => row.Id).ValueGeneratedNever();
            administrator.Property(row => row.Name).HasMaxLength(Administrator.MaxNameLength);
            administrator.Property(row => row.NameKey).HasMaxLength(Administrator.MaxNameLength);
            administrator.HasIndex(row => row.NameKey).IsUnique();
            administrator.HasIndex(row => row.SetupCodeHash).IsUnique();
        });

        modelBuilder.Entity<AdminSession>(session =>
        {
            session.ToTable("admin_sessions");
            session.Property(row => row.Id).ValueGeneratedNever();
            session.HasIndex(row => row.TokenHash).IsUnique();
            session.HasOne<Administrator>().WithMany().HasForeignKey(row => row.AdministratorId).OnDelete(DeleteBehavior.Cascade);
        });

        // Without keys to other tables: a record outlives what it is about.
        modelBuilder.Entity<AuditRecord>(record =>
        {
            record.ToTable("audit_records");
            record.Property(row => row.Action).HasConversion(Word<AuditAction>()).HasMaxLength(32);
            record.HasIndex(row => row.At);
            record.HasIndex(row => row.UserId);
        });

        modelBuilder.Entity<DataProtectionKey>().ToTable("data_protection_keys");

        // PostgreSQL folds unquoted names to lower case; snake_case keeps queries by hand readable.
        foreach (IMutableEntityType entity in modelBuilder.Model.GetEntityTypes())
        {
            foreach (IMutableProperty property in entity.GetProperties())
            {
                property.SetColumnName(SnakeCase(property.Name));
            }
        }
    }

    /// <summary>Stored as a word instead of a number, so that the order in the code does not matter.</summary>
    /// <summary>How a value of an enumeration is stored, for queries written in SQL.</summary>
    internal static string StoredWord<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

    private static ValueConverter<T, string> Word<T>() where T : struct, Enum =>
        new(value => StoredWord(value), text => Enum.Parse<T>(text, true));

    private static string SnakeCase(string name) => WordStart().Replace(name, "_").ToLowerInvariant();

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])")]
    private static partial Regex WordStart();
}
