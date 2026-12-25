using System.Buffers.Text;
using System.Text;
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

    /// <summary>Where the next page of channels by name begins: after this one. Opaque to clients.</summary>
    public static string Cursor(Guid id, string name) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"{id:N}{Key(name)}"));

    /// <returns><c>null</c> if <paramref name="text"/> is not a <see cref="Cursor"/>.</returns>
    public static (string NameKey, Guid Id)? ParseCursor(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > 512 || !Base64Url.IsValid(text))
        {
            return null;
        }

        string plain = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(text));
        return plain.Length > 32 && Guid.TryParseExact(plain[..32], "N", out Guid id) ? (plain[32..], id) : null;
    }
}
