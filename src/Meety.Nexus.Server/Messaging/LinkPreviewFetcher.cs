using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Meety.Nexus.Server.Storage;

namespace Meety.Nexus.Server.Messaging;

/// <summary>A picture of a page, checked from its bytes.</summary>
public sealed record FetchedImage(string ContentType, int Width, int Height, byte[] Content);

/// <summary>What a page says about itself. All <c>null</c>: there is nothing to show.</summary>
public sealed record FetchedPreview(string? Site, string? Title, string? Description, FetchedImage? Image)
{
    public static FetchedPreview Nothing { get; } = new(null, null, null, null);

    public bool IsEmpty => Title is null && Description is null && Image is null;
}

/// <summary>Fetches pages for previews, with the guards of a server that fetches what users name: only <c>http</c> and
/// <c>https</c> on their usual ports, only to public addresses (checked when connecting, also after a redirect, so a
/// name that points inside cannot be used to reach the server's own network), no cookies, no proxy, a time limit and
/// limits for the bytes read.</summary>
public sealed partial class LinkPreviewFetcher : IDisposable
{
    /// <summary>Large enough for pages that put their tags after big scripts in the head: YouTube's are near 830 KB.</summary>
    public const int MaxPageBytes = 2 * 1024 * 1024;

    /// <summary>Names this server and, after it, the token of a known preview client: some sites, YouTube among them,
    /// leave the tags out of the page for clients they do not know.</summary>
    internal const string UserAgent = "Mozilla/5.0 (compatible; MeetyNexus; link preview) facebookexternalhit/1.1";
    public const int MaxRedirects = 3;
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    private readonly HttpClient _http;
    private readonly ILogger<LinkPreviewFetcher> _logger;

    public LinkPreviewFetcher(ILogger<LinkPreviewFetcher> logger)
        : this(logger, new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(4),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectCallback = ConnectToPublicAsync,
        })
    {
    }

    internal LinkPreviewFetcher(ILogger<LinkPreviewFetcher> logger, HttpMessageHandler handler)
    {
        _logger = logger;
        _http = new HttpClient(handler) { Timeout = Timeout };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        _http.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml;q=0.9,image/*;q=0.8");
        _http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en;q=0.8");
    }

    /// <returns>What the page says, <see cref="FetchedPreview.Nothing"/> if there is nothing to show, or <c>null</c> if it
    /// could not be reached now: worth trying again later.</returns>
    public async Task<FetchedPreview?> FetchAsync(Uri address, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        try
        {
            using HttpResponseMessage? answer = await GetAsync(address, cancellationToken).ConfigureAwait(false);
            if (answer is null)
            {
                return FetchedPreview.Nothing;
            }

            if (!answer.IsSuccessStatusCode)
            {
                return (int)answer.StatusCode is 408 or 425 or 429 or >= 500 ? null : FetchedPreview.Nothing;
            }

            Uri page = answer.RequestMessage?.RequestUri ?? address;
            string? type = answer.Content.Headers.ContentType?.MediaType;
            if (type is not null && type.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                FetchedImage? image = await ImageFromAsync(answer, cancellationToken).ConfigureAwait(false);
                return image is null ? FetchedPreview.Nothing : new FetchedPreview(page.Host, null, null, image);
            }

            if (type is not ("text/html" or "application/xhtml+xml"))
            {
                return FetchedPreview.Nothing;
            }

            byte[] bytes = await ReadAsync(answer.Content, MaxPageBytes, allowCut: true, cancellationToken).ConfigureAwait(false) ?? [];
            PageFacts facts = Read(Decode(bytes, answer.Content.Headers.ContentType?.CharSet), page);
            FetchedImage? picture = facts.Image is { } imageAddress
                ? await FetchImageAsync(imageAddress, cancellationToken).ConfigureAwait(false)
                : null;
            FetchedPreview preview = new(facts.Site ?? page.Host, facts.Title, facts.Description, picture);
            return preview.IsEmpty ? FetchedPreview.Nothing : preview;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or SocketException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            NotReached(_logger, exception);
            return null;
        }
    }

    public void Dispose() => _http.Dispose();

    /// <summary>The facts of a page, from its <c>head</c>: Open Graph first, then Twitter's, then the plain title and
    /// description.</summary>
    internal sealed record PageFacts(string? Site, string? Title, string? Description, Uri? Image);

    internal static PageFacts Read(string html, Uri page)
    {
        int end = html.IndexOf("</head", StringComparison.OrdinalIgnoreCase);
        string head = end >= 0 ? html[..end] : html;
        Dictionary<string, string> meta = new(StringComparer.OrdinalIgnoreCase);
        foreach (Match tag in MetaTag().Matches(head))
        {
            string? key = null;
            string? content = null;
            foreach (Match attribute in Attribute().Matches(tag.Value))
            {
                string name = attribute.Groups["name"].Value;
                string value = attribute.Groups["double"].Success ? attribute.Groups["double"].Value
                    : attribute.Groups["single"].Success ? attribute.Groups["single"].Value
                    : attribute.Groups["bare"].Value;
                if (name.Equals("property", StringComparison.OrdinalIgnoreCase) || name.Equals("name", StringComparison.OrdinalIgnoreCase))
                {
                    key ??= value.Trim();
                }
                else if (name.Equals("content", StringComparison.OrdinalIgnoreCase))
                {
                    content = value;
                }
            }

            if (key is not null && content is not null)
            {
                meta.TryAdd(key, content);
            }
        }

        string? Pick(params string[] keys) =>
            keys.Select(key => meta.TryGetValue(key, out string? value) ? value : null).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

        Match title = TitleTag().Match(head);
        string? image = Pick("og:image:secure_url", "og:image:url", "og:image", "twitter:image", "twitter:image:src");
        return new PageFacts(
            Clean(Pick("og:site_name", "application-name"), LinkPreview.MaxSiteLength),
            Clean(Pick("og:title", "twitter:title") ?? (title.Success ? title.Groups["text"].Value : null), LinkPreview.MaxTitleLength),
            Clean(Pick("og:description", "twitter:description", "description"), LinkPreview.MaxDescriptionLength),
            image is not null && Uri.TryCreate(page, WebUtility.HtmlDecode(image).Trim(), out Uri? found) && found.Scheme is "http" or "https"
                ? found
                : null);
    }

    /// <summary>Whether a connection may go to this address: public unicast only.</summary>
    internal static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            byte[] b = address.GetAddressBytes();
            return !(b[0] is 0 or 10 or 127 or >= 224
                || (b[0] == 100 && b[1] is >= 64 and <= 127)
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 172 && b[1] is >= 16 and <= 31)
                || (b[0] == 192 && b[1] == 0 && b[2] is 0 or 2)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 198 && b[1] is 18 or 19)
                || (b[0] == 198 && b[1] == 51 && b[2] == 100)
                || (b[0] == 203 && b[1] == 0 && b[2] == 113));
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return false;
        }

        byte[] v6 = address.GetAddressBytes();
        bool nat64 = v6[0] == 0 && v6[1] == 0x64 && v6[2] == 0xff && v6[3] == 0x9b;
        return !(IPAddress.IsLoopback(address) || address.Equals(IPAddress.IPv6Any) || address.IsIPv6LinkLocal || address.IsIPv6SiteLocal
            || address.IsIPv6Multicast || address.IsIPv6UniqueLocal || nat64
            || (v6[0] == 0x20 && v6[1] == 0x01 && v6[2] == 0x0d && v6[3] == 0xb8)
            || (v6[0] == 0x20 && v6[1] == 0x02)
            || v6.Take(10).All(part => part == 0));
    }

    private static async ValueTask<Stream> ConnectToPublicAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        IPAddress[] found = IPAddress.TryParse(context.DnsEndPoint.Host, out IPAddress? literal)
            ? [literal]
            : await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken).ConfigureAwait(false);
        IPAddress[] allowed = [.. found.Where(IsPublic)];
        if (allowed.Length == 0)
        {
            throw new HttpRequestException("The address is not a public one.");
        }

        Socket socket = new(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static bool Allowed(Uri address) =>
        address.IsAbsoluteUri && address.Scheme is "http" or "https" && address.Port is 80 or 443 && string.IsNullOrEmpty(address.UserInfo);

    /// <summary>The answer after up to <see cref="MaxRedirects"/> redirects; <c>null</c> for an address that may not be
    /// fetched.</summary>
    private async Task<HttpResponseMessage?> GetAsync(Uri address, CancellationToken cancellationToken)
    {
        Uri current = address;
        for (int hop = 0; hop <= MaxRedirects; hop++)
        {
            if (!Allowed(current))
            {
                return null;
            }

            HttpResponseMessage answer = await _http.GetAsync(current, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if ((int)answer.StatusCode is 301 or 302 or 303 or 307 or 308 && answer.Headers.Location is { } location)
            {
                answer.Dispose();
                current = location.IsAbsoluteUri ? location : new Uri(current, location);
                continue;
            }

            return answer;
        }

        return null;
    }

    private async Task<FetchedImage?> FetchImageAsync(Uri address, CancellationToken cancellationToken)
    {
        using HttpResponseMessage? answer = await GetAsync(address, cancellationToken).ConfigureAwait(false);
        return answer is { IsSuccessStatusCode: true } ? await ImageFromAsync(answer, cancellationToken).ConfigureAwait(false) : null;
    }

    private static async Task<FetchedImage?> ImageFromAsync(HttpResponseMessage answer, CancellationToken cancellationToken)
    {
        byte[]? bytes = await ReadAsync(answer.Content, LinkPreviewImage.MaxBytes, allowCut: false, cancellationToken).ConfigureAwait(false);
        if (bytes is null)
        {
            return null;
        }

        FileFacts facts = AttachmentContent.Inspect(bytes, null);
        return facts is { Width: { } width, Height: { } height } && AttachmentContent.MayShowInline(facts.ContentType)
            && facts.ContentType.StartsWith("image/", StringComparison.Ordinal)
            ? new FetchedImage(facts.ContentType, width, height, bytes)
            : null;
    }

    /// <summary>At most <paramref name="limit"/> bytes: with <paramref name="allowCut"/> the first ones of a longer
    /// answer, else <c>null</c> for it.</summary>
    private static async Task<byte[]?> ReadAsync(HttpContent content, int limit, bool allowCut, CancellationToken cancellationToken)
    {
        if (!allowCut && content.Headers.ContentLength > limit)
        {
            return null;
        }

        Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            byte[] buffer = new byte[limit + 1];
            int count = 0;
            while (count < buffer.Length)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(count), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                count += read;
            }

            if (count > limit)
            {
                return allowCut ? buffer[..limit] : null;
            }

            return buffer[..count];
        }
    }

    private static string Decode(byte[] bytes, string? charset)
    {
        Encoding encoding = Encoding.UTF8;
        if (!string.IsNullOrWhiteSpace(charset))
        {
            try
            {
                encoding = Encoding.GetEncoding(charset.Trim('"', ' '));
            }
            catch (ArgumentException)
            {
                // Unknown: UTF-8, as most pages are.
            }
        }

        return encoding.GetString(bytes);
    }

    /// <summary>Entities decoded, spaces collapsed, at most <paramref name="max"/> characters without cutting one in two.</summary>
    private static string? Clean(string? text, int max)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string plain = Spaces().Replace(WebUtility.HtmlDecode(text), " ").Trim();
        plain = new string([.. plain.Where(c => !char.IsControl(c))]);
        if (plain.Length == 0)
        {
            return null;
        }

        if (plain.Length <= max)
        {
            return plain;
        }

        int keep = 0;
        TextElementEnumerator walk = StringInfo.GetTextElementEnumerator(plain);
        while (walk.MoveNext() && walk.ElementIndex + ((string)walk.Current).Length <= max - 1)
        {
            keep = walk.ElementIndex + ((string)walk.Current).Length;
        }

        return string.Concat(plain.AsSpan(0, keep).TrimEnd(), "…");
    }

    [GeneratedRegex(@"<meta\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MetaTag();

    [GeneratedRegex(@"(?<name>[\w:-]+)\s*=\s*(?:""(?<double>[^""]*)""|'(?<single>[^']*)'|(?<bare>[^\s""'>]+))", RegexOptions.CultureInvariant)]
    private static partial Regex Attribute();

    [GeneratedRegex(@"<title\b[^>]*>(?<text>[\s\S]*?)</title>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TitleTag();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    [LoggerMessage(EventId = 4120, Level = LogLevel.Debug, Message = "A linked page could not be fetched for its preview")]
    private static partial void NotReached(ILogger logger, Exception exception);
}
