using System.Text.RegularExpressions;

namespace Meety.Nexus.Server.Messaging;

/// <summary>The web addresses of a message that get a preview: <c>http</c> and <c>https</c> addresses outside code, bare or
/// in a Markdown link, each once, in the order of the text.</summary>
public static partial class LinkAddresses
{
    /// <summary>At most <paramref name="limit"/> addresses.</summary>
    public static IReadOnlyList<string> Find(string? text, int limit)
    {
        List<string> found = [];
        if (string.IsNullOrEmpty(text))
        {
            return found;
        }

        foreach (string line in Mentions.Prose(text))
        {
            foreach (Match match in Address().Matches(line))
            {
                string address = Trimmed(match.Value);
                if (address.Length > Storage.LinkPreview.MaxUrlLength
                    || !Uri.TryCreate(address, UriKind.Absolute, out Uri? uri)
                    || uri.Scheme is not ("http" or "https")
                    || string.IsNullOrEmpty(uri.Host)
                    || found.Contains(address, StringComparer.Ordinal))
                {
                    continue;
                }

                found.Add(address);
                if (found.Count == limit)
                {
                    return found;
                }
            }
        }

        return found;
    }

    /// <summary>Without what ends the sentence around it: punctuation at its end, and a closing bracket that it did not open.</summary>
    private static string Trimmed(string address)
    {
        string text = address.TrimEnd('.', ',', ';', ':', '!', '?', '\'', '"', '*', '_', '~');
        while (text.EndsWith(')') && text.Count(c => c is ')') > text.Count(c => c is '('))
        {
            text = text[..^1].TrimEnd('.', ',', ';', ':', '!', '?');
        }

        return text;
    }

    [GeneratedRegex(@"(?<![\w/])https?://[^\s<>\[\]`""]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Address();
}
