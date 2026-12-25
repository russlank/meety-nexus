using System.ComponentModel.DataAnnotations;

namespace Meety.Nexus.Server.Messaging;

/// <summary>Settings under <c>Nexus:Messages</c>: conversations between users.</summary>
public sealed class MessagingOptions
{
    public const string SectionName = "Nexus:Messages";

    /// <summary>Off: no conversations can be read or written, and the clients hide them. Nothing is deleted.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Members of a group, with its owners.</summary>
    [Range(2, 1000)]
    public int MaxMembers { get; set; } = 100;

    /// <summary>Messages that one user can send in a minute, in all conversations together.</summary>
    [Range(1, 10_000)]
    public int MessagesPerMinute { get; set; } = 60;

    /// <summary>Conversations that one user can create in an hour.</summary>
    [Range(1, 10_000)]
    public int ConversationsPerHour { get; set; } = 30;

    /// <summary>Under <c>Nexus:Messages:Channels</c>.</summary>
    public ChannelOptions Channels { get; set; } = new();
}

/// <summary>Who may create channels.</summary>
public enum ChannelCreators
{
    /// <summary>Every user.</summary>
    Everyone,

    /// <summary>Only administrators, in Nexus Admin.</summary>
    Administrators,
}

/// <summary>Settings under <c>Nexus:Messages:Channels</c>.</summary>
public sealed class ChannelOptions
{
    public ChannelCreators Creators { get; set; } = ChannelCreators.Everyone;

    /// <summary>Who makes incoming webhooks.</summary>
    public WebhookManagers Webhooks { get; set; } = WebhookManagers.Owners;

    /// <summary>Messages that one webhook can post in a minute.</summary>
    [Range(1, 10_000)]
    public int WebhookMessagesPerMinute { get; set; } = 30;
}

/// <summary>Who makes incoming webhooks for channels.</summary>
public enum WebhookManagers
{
    /// <summary>Owners of the channel, and administrators.</summary>
    Owners,

    /// <summary>Only administrators, in Nexus Admin.</summary>
    Administrators,

    /// <summary>Nobody; existing webhooks accept no messages.</summary>
    Off,
}
