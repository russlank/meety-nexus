using System.Security.Cryptography;
using System.Text;
using Meety.Nexus.Server.Accounts;
using Meety.Nexus.Server.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Meety.Nexus.Server.Messaging;

/// <summary>A preview as members see it: only one that was fetched and has something to show.</summary>
public sealed record LinkPreviewView(Guid Id, string Url, string? Site, string? Title, string? Description, bool HasImage, int? ImageWidth, int? ImageHeight);

/// <summary>Which previews the messages show. Writing links costs nothing while previews are switched off; the fetching
/// is done by <see cref="LinkPreviewWorker"/>, woken here.</summary>
public sealed class LinkPreviews(IOptions<LinkPreviewOptions> options, ConversationAccess access, Changes changes) : IDisposable
{
    private readonly SemaphoreSlim _wake = new(0, 1);

    /// <summary>The operator allows previews. Administrators can still switch them off, and users for their own links.</summary>
    public bool Enabled => options.Value.Enabled;

    public int RetentionDays => options.Value.RetentionDays;

    /// <summary>The operator allows previews and administrators have them on.</summary>
    public async Task<bool> IsOnAsync(CancellationToken cancellationToken) =>
        Enabled && await access.ReadAsync(database => database.LinkPreviewsAsync(cancellationToken), cancellationToken).ConfigureAwait(false);

    /// <summary>Whether links in the own user's messages get previews.</summary>
    public async Task<bool> OwnLinksAsync(SignedInDevice device, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        return await access.ReadAsync(async database => await database.Users.Where(user => user.Id == device.User.Id)
            .Select(user => (bool?)user.LinkPreviews).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false), cancellationToken)
            .ConfigureAwait(false) ?? throw new SignedOutException();
    }

    /// <summary>For the messages written from now on, and those edited later. The own devices learn of it with a new revision.</summary>
    public Task SetOwnLinksAsync(SignedInDevice device, bool preview, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        Guid me = device.User.Id;
        return changes.RunAsync([me], async change =>
        {
            await change.RequireSignedInAsync(device).ConfigureAwait(false);
            if (await change.Database.Users.Where(user => user.Id == me && user.LinkPreviews != preview)
                .ExecuteUpdateAsync(set => set.SetProperty(user => user.LinkPreviews, preview), CancellationToken.None).ConfigureAwait(false) > 0)
            {
                await change.RaiseRevisionsAsync(me).ConfigureAwait(false);
            }

            return true;
        }, cancellationToken);
    }

    /// <summary>The links of the message, as its text is now; earlier ones are replaced. A deleted message has none.
    /// Addresses not seen before become pending previews.</summary>
    internal async Task WriteAsync(ConversationScope scope, Message message)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(message);
        if (!Enabled)
        {
            return;
        }

        await scope.Database.MessageLinks.Where(row => row.MessageId == message.Id).ExecuteDeleteAsync(CancellationToken.None).ConfigureAwait(false);
        IReadOnlyList<string> addresses = message.DeletedAt is null ? LinkAddresses.Find(message.Text, MessageLink.MaxPerMessage) : [];
        if (addresses.Count == 0
            || !await scope.Database.LinkPreviewsAsync(CancellationToken.None).ConfigureAwait(false)
            || (message.AuthorId is { } author && !await scope.Database.Users.Where(user => user.Id == author)
                .Select(user => user.LinkPreviews).SingleOrDefaultAsync(CancellationToken.None).ConfigureAwait(false)))
        {
            return;
        }

        bool added = false;
        for (int position = 0; position < addresses.Count; position++)
        {
            string address = addresses[position];
            byte[] hash = Hash(address);
            // Two conversations may name a new address at once: the second one takes the row of the first.
            added |= await scope.Database.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO link_previews (id, url, url_hash, state, attempts, created_at) VALUES ({Guid.NewGuid()}, {address}, {hash}, 'pending', 0, {scope.Change.Now}) ON CONFLICT (url_hash) DO NOTHING",
                CancellationToken.None).ConfigureAwait(false) > 0;
            Guid id = await scope.Database.LinkPreviews.Where(row => row.UrlHash == hash).Select(row => row.Id)
                .SingleAsync(CancellationToken.None).ConfigureAwait(false);
            scope.Database.MessageLinks.Add(new MessageLink { MessageId = message.Id, Position = position, PreviewId = id });
        }

        if (added)
        {
            // Before the commit: the worker waits a moment after a wake, and looks again on its own anyway.
            Wake();
        }
    }

    /// <summary>The previews to show, per message. Previews fetched while they were switched on stay shown.</summary>
    internal static async Task<ILookup<Guid, LinkPreviewView>> ForAsync(NexusDbContext database, Guid[] messages, CancellationToken cancellationToken)
    {
        var rows = await (from link in database.MessageLinks
                          join preview in database.LinkPreviews on link.PreviewId equals preview.Id
                          where messages.Contains(link.MessageId) && preview.State == LinkPreviewState.Ready
                          orderby link.MessageId, link.Position
                          select new
                          {
                              link.MessageId,
                              preview.Id,
                              preview.Url,
                              preview.Site,
                              preview.Title,
                              preview.Description,
                              HasImage = preview.ImageType != null,
                              preview.ImageWidth,
                              preview.ImageHeight,
                          }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.ToLookup(row => row.MessageId, row => new LinkPreviewView(
            row.Id, row.Url, row.Site, row.Title, row.Description, row.HasImage, row.ImageWidth, row.ImageHeight));
    }

    /// <summary>The picture of a preview that a message of the conversation shows, for a member who can see that message.</summary>
    public Task<PictureFile?> FindImageAsync(SignedInDevice device, Guid id, Guid preview, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        Guid me = device.User.Id;
        return access.ReadAsync(async database =>
        {
            if (await database.ConversationMembers.Where(member => member.ConversationId == id && member.UserId == me)
                .Select(member => (long?)member.VisibleAfter).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false) is not { } after)
            {
                return null;
            }

            return await (
                from link in database.MessageLinks
                join message in MessageVisibility.Visible(database, id, after) on link.MessageId equals message.Id
                join row in database.LinkPreviews on link.PreviewId equals row.Id
                join image in database.LinkPreviewImages on row.Id equals image.PreviewId
                where link.PreviewId == preview && message.DeletedAt == null && row.State == LinkPreviewState.Ready && row.ImageType != null
                select new PictureFile(row.ImageType!, image.Content))
                .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public void Dispose() => _wake.Dispose();

    internal static byte[] Hash(string address) => SHA256.HashData(Encoding.UTF8.GetBytes(address));

    /// <summary>Tells the worker that there is something to fetch.</summary>
    internal void Wake()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // Already woken.
        }
    }

    /// <summary>Until woken, or the time is up.</summary>
    internal Task<bool> WaitAsync(TimeSpan most, CancellationToken cancellationToken) => _wake.WaitAsync(most, cancellationToken);
}
