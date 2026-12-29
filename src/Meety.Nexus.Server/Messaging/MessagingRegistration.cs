using Meety.Nexus.Server.Diagnostics;
using Meety.Nexus.Server.Files;
using Microsoft.Extensions.Options;

namespace Meety.Nexus.Server.Messaging;

public static class MessagingRegistration
{
    /// <summary>Conversations, their messages and files. The typing notices come from the events.</summary>
    public static void AddMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<MessagingOptions>().Bind(configuration.GetSection(MessagingOptions.SectionName)).ValidateDataAnnotations()
            .Validate(messaging => messaging.Channels.WebhookMessagesPerMinute is >= 1 and <= 10_000,
                "Nexus:Messages:Channels:WebhookMessagesPerMinute is between 1 and 10000.");
        services.AddOptions<LinkPreviewOptions>().Bind(configuration.GetSection(LinkPreviewOptions.SectionName)).ValidateDataAnnotations();
        services.AddSingleton<LinkPreviews>();
        services.AddSingleton<LinkPreviewFetcher>();
        services.AddHostedService<LinkPreviewWorker>();
        services.AddSingleton<ConversationAccess>();
        services.AddSingleton<Conversations>();
        services.AddSingleton<Channels>();
        services.AddSingleton<ConversationMessages>();
        services.AddSingleton<Webhooks>();

        services.AddOptions<AttachmentOptions>().Bind(configuration.GetSection(AttachmentOptions.SectionName)).ValidateDataAnnotations();
        services.AddFileStore(configuration);
        services.AddSingleton<IAttachmentPolicy, AcceptAllAttachments>();
        services.AddSingleton<IUploadTransform, PhotoLocation>();
        services.AddSingleton<AttachmentStore>();
        services.AddSingleton<FileStates>();
        services.AddSingleton<Attachments>();
        services.AddSingleton<FileChecks>();
        services.AddHostedService<AttachmentHousekeeping>();
        services.AddHealthChecks().AddCheck<AttachmentStoreHealthCheck>("files", tags: [DiagnosticsEndpoints.ReadyTag]);
    }

    /// <summary>Reads the settings, so that wrong ones stop the server at its start.</summary>
    public static void CheckMessagingSettings(this IServiceProvider services)
    {
        _ = services.GetRequiredService<IOptions<MessagingOptions>>().Value;
        _ = services.GetRequiredService<IOptions<AttachmentOptions>>().Value;
        _ = services.GetRequiredService<IOptions<FileStoreOptions>>().Value;
    }
}
