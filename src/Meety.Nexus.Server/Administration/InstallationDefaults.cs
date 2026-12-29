using Meety.Nexus.Server.Messaging;
using Meety.Nexus.Server.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Meety.Nexus.Server.Administration;

/// <param name="NewUsersRemovePhotoLocation">New accounts begin with the location removed from their photos. Existing accounts
/// keep their own choice.</param>
/// <param name="LinkPreviews">Links in messages get previews, fetched by this server; users can switch them off for their own
/// links. Only works while <see cref="LinkPreviewsAllowed"/>.</param>
/// <param name="LinkPreviewsAllowed">The operator allows previews (<c>NEXUS_LINK_PREVIEWS</c>). Not changed here.</param>
/// <param name="LinkPreviewDays">Days a fetched preview is kept (<c>NEXUS_LINK_PREVIEW_DAYS</c>). Not changed here.</param>
public sealed record InstallationDefaultsInfo(bool NewUsersRemovePhotoLocation, bool LinkPreviews, bool LinkPreviewsAllowed, int LinkPreviewDays);

/// <summary>Only what is named changes.</summary>
/// <param name="NewUsersRemovePhotoLocation">New accounts begin with the location removed from their photos.</param>
/// <param name="LinkPreviews">Links in messages get previews. Switched off, nothing more is fetched; previews fetched before
/// stay until they are removed.</param>
public sealed record InstallationSettingsChange(bool? NewUsersRemovePhotoLocation = null, bool? LinkPreviews = null);

/// <summary>What administrators decide for the whole installation: the only row of <see cref="InstallationSettings"/>.</summary>
public sealed class InstallationDefaults(Changes changes, IDbContextFactory<NexusDbContext> contexts, IOptions<LinkPreviewOptions> previews)
{
    public async Task<InstallationDefaultsInfo> GetAsync(CancellationToken cancellationToken)
    {
        NexusDbContext database = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (database.ConfigureAwait(false))
        {
            return Info(await database.InstallationSettings.SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) ?? new InstallationSettings());
        }
    }

    /// <summary>Records a change only if something changes.</summary>
    public Task<InstallationDefaultsInfo> ChangeAsync(Actor actor, InstallationSettingsChange wanted, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        return changes.RunAsync([], async change =>
        {
            InstallationSettings? row = await change.Database.InstallationSettings
                .SingleOrDefaultAsync(settings => settings.Id == InstallationSettings.OnlyId, CancellationToken.None).ConfigureAwait(false);
            if (row is null)
            {
                row = new InstallationSettings();
                change.Database.InstallationSettings.Add(row);
            }

            bool added = change.Database.Entry(row).State is EntityState.Added;
            bool photos = wanted.NewUsersRemovePhotoLocation is { } remove && remove != row.NewUsersRemovePhotoLocation;
            bool links = wanted.LinkPreviews is { } preview && preview != row.LinkPreviews;
            row.NewUsersRemovePhotoLocation = wanted.NewUsersRemovePhotoLocation ?? row.NewUsersRemovePhotoLocation;
            row.LinkPreviews = wanted.LinkPreviews ?? row.LinkPreviews;
            if (added || photos || links)
            {
                await change.RecordAsync(actor, AuditAction.ChangeSettings).ConfigureAwait(false);
            }

            return Info(row);
        }, cancellationToken);
    }

    private InstallationDefaultsInfo Info(InstallationSettings row) =>
        new(row.NewUsersRemovePhotoLocation, row.LinkPreviews, previews.Value.Enabled, previews.Value.RetentionDays);
}
