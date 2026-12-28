using Meety.Nexus.Server.Storage;
using Microsoft.EntityFrameworkCore;

namespace Meety.Nexus.Server.Messaging;

/// <summary>Fetches pending previews while previews are switched on, and has the messages that show a new one sent again.
/// An address that cannot be reached is tried <see cref="Attempts"/> times, <see cref="RetryAfter"/> apart. Previews that
/// no message links any more go after <see cref="UnlinkedFor"/>.</summary>
public sealed partial class LinkPreviewWorker(
    LinkPreviews previews, LinkPreviewFetcher fetcher, Changes changes, ConversationAccess access, DatabaseOwner owner, TimeProvider time,
    ILogger<LinkPreviewWorker> logger) : BackgroundService
{
    public const int Attempts = 3;
    internal static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(10);
    internal static readonly TimeSpan UnlinkedFor = TimeSpan.FromDays(1);
    private const int Batch = 8;
    private const int AtOnce = 4;
    private static readonly TimeSpan Round = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan SweepEvery = TimeSpan.FromHours(1);

    private DateTimeOffset _swept = DateTimeOffset.MinValue;
    private bool _failing;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!previews.Enabled)
        {
            return;
        }

        try
        {
            while (true)
            {
                if (owner.Current is { } ownership)
                {
                    using CancellationTokenSource ending = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, ownership.Lost);
                    await LookAsync(ownership, ending.Token).ConfigureAwait(false);
                }

                if (await previews.WaitAsync(Round, stoppingToken).ConfigureAwait(false))
                {
                    await Task.Delay(Settle, time, stoppingToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping.
        }
    }

    /// <summary>Fetches what is due, in batches until none is left; for tests.</summary>
    internal async Task LookAsync(Ownership ownership, CancellationToken cancellationToken)
    {
#pragma warning disable CA1031 // A database that is away, or one page, must not end the worker.
        try
        {
            while (await FetchBatchAsync(ownership, cancellationToken).ConfigureAwait(false) == Batch)
            {
            }

            if (time.GetUtcNow() - _swept >= SweepEvery)
            {
                await SweepAsync(ownership, cancellationToken).ConfigureAwait(false);
                _swept = time.GetUtcNow();
            }

            _failing = false;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            if (!_failing)
            {
                _failing = true;
                CannotFetch(logger, exception);
            }
        }
#pragma warning restore CA1031
    }

    private async Task<int> FetchBatchAsync(Ownership ownership, CancellationToken cancellationToken)
    {
        var due = await changes.RunAsync([], change =>
        {
            DateTimeOffset retry = change.Now - RetryAfter;
            return change.Database.LinkPreviews
                .Where(row => row.State == LinkPreviewState.Pending && (row.FetchedAt == null || row.FetchedAt <= retry))
                .OrderBy(row => row.CreatedAt)
                .Select(row => new { row.Id, row.Url })
                .Take(Batch)
                .ToListAsync(CancellationToken.None);
        }, cancellationToken, ownership).ConfigureAwait(false);

        await Parallel.ForEachAsync(due, new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = cancellationToken },
            async (row, token) =>
            {
                FetchedPreview? found = await fetcher.FetchAsync(new Uri(row.Url), token).ConfigureAwait(false);
                if (await SaveAsync(row.Id, found, ownership, token).ConfigureAwait(false))
                {
                    await ResendAsync(row.Id, ownership, token).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
        return due.Count;
    }

    /// <returns>Whether there is something to show now.</returns>
    private Task<bool> SaveAsync(Guid id, FetchedPreview? found, Ownership ownership, CancellationToken cancellationToken) =>
        changes.RunAsync([], async change =>
        {
            LinkPreview? row = await change.Database.LinkPreviews.AsTracking().SingleOrDefaultAsync(row => row.Id == id, CancellationToken.None).ConfigureAwait(false);
            if (row is null || row.State != LinkPreviewState.Pending)
            {
                return false;
            }

            row.FetchedAt = change.Now;
            if (found is null)
            {
                row.Attempts++;
                row.State = row.Attempts >= Attempts ? LinkPreviewState.Failed : LinkPreviewState.Pending;
            }
            else if (found.IsEmpty)
            {
                row.State = LinkPreviewState.Empty;
            }
            else
            {
                row.State = LinkPreviewState.Ready;
                row.Site = found.Site;
                row.Title = found.Title;
                row.Description = found.Description;
                if (found.Image is { } image)
                {
                    row.ImageType = image.ContentType;
                    row.ImageWidth = image.Width;
                    row.ImageHeight = image.Height;
                    change.Database.LinkPreviewImages.Add(new LinkPreviewImage { PreviewId = id, Content = image.Content });
                }
            }

            await change.Database.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            return row.State == LinkPreviewState.Ready;
        }, cancellationToken, ownership);

    /// <summary>The messages that link the preview change, so that every member's client reads them again.</summary>
    private async Task ResendAsync(Guid preview, Ownership ownership, CancellationToken cancellationToken)
    {
        var linking = await access.ReadAsync(database => (
            from link in database.MessageLinks
            join message in database.Messages on link.MessageId equals message.Id
            where link.PreviewId == preview && message.DeletedAt == null
            select new { message.ConversationId, message.Id }).ToListAsync(CancellationToken.None), cancellationToken).ConfigureAwait(false);
        foreach (var conversation in linking.GroupBy(row => row.ConversationId))
        {
            Guid[] messages = [.. conversation.Select(row => row.Id)];
            await access.AsSystemAsync(conversation.Key, async scope =>
            {
                long version = scope.Advance();
                await scope.Database.Messages.Where(message => messages.Contains(message.Id))
                    .ExecuteUpdateAsync(set => set.SetProperty(message => message.ChangedIn, version), CancellationToken.None).ConfigureAwait(false);
            }, cancellationToken, ownership).ConfigureAwait(false);
        }
    }

    /// <summary>Previews that no message links any more, after <see cref="UnlinkedFor"/>; their pictures go with them.</summary>
    private Task<int> SweepAsync(Ownership ownership, CancellationToken cancellationToken) =>
        changes.RunAsync([], change =>
        {
            DateTimeOffset before = change.Now - UnlinkedFor;
            return change.Database.LinkPreviews
                .Where(row => row.CreatedAt < before && !change.Database.MessageLinks.Any(link => link.PreviewId == row.Id))
                .ExecuteDeleteAsync(CancellationToken.None);
        }, cancellationToken, ownership);

    [LoggerMessage(EventId = 4121, Level = LogLevel.Warning, Message = "Link previews cannot be fetched at the moment; trying again later")]
    private static partial void CannotFetch(ILogger logger, Exception exception);
}
