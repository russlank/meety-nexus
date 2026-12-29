using Microsoft.EntityFrameworkCore;

namespace Meety.Nexus.Server.Storage;

/// <summary>The only row of its table: what administrators decide for the whole installation in Nexus Admin.</summary>
public sealed class InstallationSettings
{
    public const short OnlyId = 1;

    public short Id { get; init; } = OnlyId;

    /// <summary>What new users get as <see cref="User.RemovesPhotoLocation"/>. Changing it changes no existing account.</summary>
    public bool NewUsersRemovePhotoLocation { get; set; } = true;

    /// <summary>Links in messages get previews, while the operator allows them (<c>Nexus:LinkPreviews:Enabled</c>).</summary>
    public bool LinkPreviews { get; set; } = true;
}

internal static class InstallationSettingsQueries
{
    /// <summary>For a new account, in the change that creates it.</summary>
    public static async Task<bool> NewUsersRemovePhotoLocationAsync(this NexusDbContext database) =>
        await database.InstallationSettings.Select(settings => (bool?)settings.NewUsersRemovePhotoLocation)
            .SingleOrDefaultAsync(CancellationToken.None).ConfigureAwait(false) ?? true;

    /// <summary>Whether administrators let links get previews; the operator's setting is checked apart.</summary>
    public static async Task<bool> LinkPreviewsAsync(this NexusDbContext database, CancellationToken cancellationToken) =>
        await database.InstallationSettings.Select(settings => (bool?)settings.LinkPreviews)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) ?? true;
}
