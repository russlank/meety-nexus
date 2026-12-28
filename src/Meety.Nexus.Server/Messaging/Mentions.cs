using System.Text.RegularExpressions;
using Meety.Nexus.Server.Storage;
using Microsoft.EntityFrameworkCore;

namespace Meety.Nexus.Server.Messaging;

/// <summary>Whom a message mentions: <c>@</c> and a login name, and in channels <c>@channel</c> (all members) and
/// <c>@here</c> (those connected now). The same rules as clients use to highlight mentions:
/// <list type="bullet">
/// <item>The <c>@</c> is not right after a letter, digit, <c>.</c>, <c>_</c>, <c>-</c>, <c>@</c> or <c>/</c>, so
/// addresses and paths are no mentions.</item>
/// <item>The name is that of a login name, any case; a <c>.</c>, <c>_</c> or <c>-</c> at its end belongs to the
/// sentence unless a member's login name ends so.</item>
/// <item>Nothing in code counts: neither in <c>`code`</c> nor in a block between lines of three backticks.</item>
/// </list></summary>
public static partial class Mentions
{
    /// <summary>All members of a channel.</summary>
    public const string Everybody = "channel";

    /// <summary>Members of a channel who are connected: their open pages notice it, nobody is woken for it.</summary>
    public const string Present = "here";

    /// <returns>The login keys that may be meant, each also without a trailing <c>.</c>, <c>_</c> or <c>-</c>.</returns>
    public static IReadOnlySet<string> Candidates(string? text)
    {
        HashSet<string> found = [];
        foreach (string line in Prose(text ?? string.Empty))
        {
            foreach (Match match in Name().Matches(line))
            {
                string name = match.Groups["name"].Value.ToLowerInvariant();
                found.Add(name);
                string trimmed = name.TrimEnd('.', '_', '-');
                if (trimmed.Length >= 2)
                {
                    found.Add(trimmed);
                }
            }
        }

        return found;
    }

    /// <summary>Writes whom the message mentions, as its text is now: members of the conversation other than its author,
    /// and in a channel whether it mentions everybody. Earlier mentions of the message are replaced.</summary>
    internal static async Task WriteAsync(ConversationScope scope, Message message)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(message);
        IReadOnlySet<string> candidates = Candidates(message.Text);
        bool channel = scope.Conversation.Kind == ConversationKind.Channel;
        message.MentionsAll = channel && candidates.Contains(Everybody);
        await scope.Database.Mentions.Where(row => row.MessageId == message.Id).ExecuteDeleteAsync(CancellationToken.None).ConfigureAwait(false);
        if (candidates.Count == 0)
        {
            return;
        }

        string[] keys = [.. candidates];
        Guid[] members = [.. scope.Members.Where(member => member != message.AuthorId)];
        List<Guid> mentioned = await scope.Database.Users
            .Where(user => members.Contains(user.Id) && keys.Contains(user.LoginKey))
            .Select(user => user.Id).ToListAsync(CancellationToken.None).ConfigureAwait(false);
        scope.Database.Mentions.AddRange(mentioned.Select(user => new Mention { MessageId = message.Id, UserId = user }));
    }

    /// <summary>The lines outside code blocks, without inline code.</summary>
    internal static IEnumerable<string> Prose(string text)
    {
        bool inBlock = false;
        foreach (string line in text.Split('\n'))
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                inBlock = !inBlock;
                continue;
            }

            if (!inBlock)
            {
                yield return InlineCode().Replace(line, " ");
            }
        }
    }

    [GeneratedRegex(@"(?<![\p{L}\p{N}._@/-])@(?<name>[A-Za-z0-9][A-Za-z0-9._-]{1,31})(?![A-Za-z0-9._-])")]
    private static partial Regex Name();

    [GeneratedRegex("`[^`]*`")]
    private static partial Regex InlineCode();
}
