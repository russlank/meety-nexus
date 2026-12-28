namespace Meety.Nexus.Server.Messaging;

/// <summary>Settings under <c>Nexus:LinkPreviews</c>.</summary>
public sealed class LinkPreviewOptions
{
    public const string SectionName = "Nexus:LinkPreviews";

    /// <summary>The server fetches the pages that messages link to, for their title, description and picture. The linked
    /// sites then see this server's address and the address of the page, so it is a decision of the operator: off unless
    /// switched on.</summary>
    public bool Enabled { get; set; }
}
