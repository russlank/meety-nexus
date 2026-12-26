using Meety.Nexus.Server.Messaging;
using Meety.Nexus.Server.Storage;
using Microsoft.EntityFrameworkCore;

namespace Meety.Nexus.Server.Administration;

/// <summary>A huddle that runs, as administrators see it: where and since when, how many are in it, never who.</summary>
/// <param name="Id">Of the huddle.</param>
/// <param name="ConversationId">Where it runs.</param>
/// <param name="Kind">A group or a channel.</param>
/// <param name="ConversationName">The channel's name, or a group's if it has one.</param>
/// <param name="State">Starting or running.</param>
/// <param name="StartedAt">When it was started.</param>
/// <param name="People">In it now, as Nexus last saw it.</param>
/// <param name="Guests">Guests in it now, as Nexus last saw it.</param>
public sealed record HuddleInfo(
    Guid Id, Guid ConversationId, ConversationKind Kind, string? ConversationName, HuddleState State, DateTimeOffset StartedAt, int People, int Guests);

/// <summary>What administrators do with huddles: see those that run, and end one for everybody, audited.</summary>
public sealed class HuddleAdministration(ConversationAccess access, IDbContextFactory<NexusDbContext> contexts)
{
    public const int PageSize = 100;

    /// <summary>The huddles that start or run, the oldest first; at most <see cref="PageSize"/>.</summary>
    public async Task<IReadOnlyList<HuddleInfo>> RunningAsync(CancellationToken cancellationToken)
    {
        NexusDbContext database = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (database.ConfigureAwait(false))
        {
            return await (
                from huddle in database.Huddles
                where huddle.State == HuddleState.Starting || huddle.State == HuddleState.Running
                join conversation in database.Conversations on huddle.ConversationId equals conversation.Id
                orderby huddle.CreatedAt, huddle.Id
                select new HuddleInfo(
                    huddle.Id, conversation.Id, conversation.Kind, conversation.Name, huddle.State, huddle.CreatedAt,
                    database.HuddlePeople.Count(person => person.HuddleId == huddle.Id && person.Present), huddle.Guests))
                .Take(PageSize).ToListAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Ends a huddle for everybody. Ending one that is over changes nothing.</summary>
    /// <returns><c>false</c> if there is no such huddle.</returns>
    public async Task<bool> EndAsync(Actor actor, Guid huddle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        Guid? conversation = await access.ReadAsync(
            database => database.Huddles.Where(row => row.Id == huddle).Select(row => (Guid?)row.ConversationId).FirstOrDefaultAsync(cancellationToken),
            cancellationToken).ConfigureAwait(false);
        if (conversation is not { } id)
        {
            return false;
        }

        bool ended = false;
        await access.AsSystemAsync(id, async scope =>
        {
            ended = false;
            if (await HuddleEnding.OpenAsync(scope.Database, id).ConfigureAwait(false) is { } open && open.Id == huddle)
            {
                await HuddleEnding.EndAsync(scope, open, HuddleEndReason.Ended).ConfigureAwait(false);
                await scope.Change.RecordAsync(actor, AuditAction.EndHuddle, subject: huddle).ConfigureAwait(false);
                ended = true;
            }
        }, cancellationToken).ConfigureAwait(false);
        if (ended)
        {
            Diagnostics.Metrics.HuddlesEnded.Add(1, new KeyValuePair<string, object?>("reason", nameof(HuddleEndReason.Ended)));
        }

        return true;
    }
}
