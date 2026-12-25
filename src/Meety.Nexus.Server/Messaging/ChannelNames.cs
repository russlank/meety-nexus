using Meety.Nexus.Server.Accounts;
using Meety.Nexus.Server.Storage;

namespace Meety.Nexus.Server.Messaging;

/// <summary>What channels may be called. A name is unique in the installation; upper and lower case are the same, and a
/// leading <c>#</c> is no part of it.</summary>
public static class ChannelNames
{
    public const string Rule = "A channel name has 1 to 80 visible characters, on one line.";

    /// <returns>The name as it is stored, or <c>null</c> if it is not acceptable.</returns>
    public static string? Clean(string? input)
    {
        string? trimmed = input?.Trim().TrimStart('#');
        return Names.Clean(trimmed, Conversation.MaxNameLength);
    }

    /// <summary>The form in which names are compared: of a cleaned name.</summary>
    public static string Key(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.ToLowerInvariant();
    }

    /// <summary>A topic: one line, at most <see cref="Conversation.MaxTopicLength"/> characters; empty removes it.</summary>
    /// <returns>The topic as it is stored (<c>""</c> for none), or <c>null</c> if it is not acceptable.</returns>
    public static string? CleanTopic(string? input)
    {
        string topic = (input ?? string.Empty).Trim();
        return topic.Length == 0 ? string.Empty : Names.Clean(topic, Conversation.MaxTopicLength);
    }
}
