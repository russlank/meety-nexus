namespace Meety.Nexus.Server.Storage;

/// <summary>Where the preview of an address is.</summary>
public enum LinkPreviewState
{
    /// <summary>Not fetched yet.</summary>
    Pending,

    /// <summary>Fetched, with something to show.</summary>
    Ready,

    /// <summary>Fetched, and there is nothing to show (no page, or no title, description or picture).</summary>
    Empty,

    /// <summary>Could not be fetched after every attempt; shown as nothing.</summary>
    Failed,
}

/// <summary>What a linked page says about itself: one row per address, shared by every message that links it. Only the
/// server fetches the page, when previews are switched on, so no client contacts the linked site for it.</summary>
public sealed class LinkPreview
{
    public const int MaxUrlLength = 2048;
    public const int MaxSiteLength = 100;
    public const int MaxTitleLength = 300;
    public const int MaxDescriptionLength = 600;
    public const int MaxImageTypeLength = 32;

    public required Guid Id { get; init; }

    /// <summary>The address as written in the message, an absolute http or https address.</summary>
    public required string Url { get; init; }

    /// <summary>SHA-256 of <see cref="Url"/>: unique, as the address itself may be too long for an index.</summary>
    public required byte[] UrlHash { get; init; }

    public LinkPreviewState State { get; set; }

    /// <summary>Failed fetches so far; after the last one, <see cref="LinkPreviewState.Failed"/>.</summary>
    public int Attempts { get; set; }

    public string? Site { get; set; }

    public string? Title { get; set; }

    public string? Description { get; set; }

    /// <summary>Of the picture in <see cref="LinkPreviewImage"/>, if there is one.</summary>
    public string? ImageType { get; set; }

    public int? ImageWidth { get; set; }

    public int? ImageHeight { get; set; }

    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>When it was fetched, or last tried.</summary>
    public DateTimeOffset? FetchedAt { get; set; }
}

/// <summary>The picture of a preview, apart from it, so that lists of previews do not read the bytes.</summary>
public sealed class LinkPreviewImage
{
    public const int MaxBytes = 1024 * 1024;

    public required Guid PreviewId { get; init; }

    public required byte[] Content { get; init; }
}

/// <summary>An address in a message, in the order of the text: which preview it shows.</summary>
public sealed class MessageLink
{
    /// <summary>The most addresses of one message that get a preview.</summary>
    public const int MaxPerMessage = 3;

    public required Guid MessageId { get; init; }

    public required int Position { get; init; }

    public required Guid PreviewId { get; init; }
}
