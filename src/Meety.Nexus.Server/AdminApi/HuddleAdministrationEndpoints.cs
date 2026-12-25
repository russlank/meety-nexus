using Meety.Nexus.Server.Administration;
using Meety.Nexus.Server.Hosting;

namespace Meety.Nexus.Server.AdminApi;

/// <summary>Huddles that run: where and how many are in them, never who; and ending one.</summary>
public static class HuddleAdministrationEndpoints
{
    /// <param name="Huddles">Oldest first, at most 100.</param>
    public sealed record HuddleListAnswer(IReadOnlyList<HuddleInfo> Huddles);

    internal static void MapHuddleAdministrationEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/huddles", ListAsync).WithName("AdminHuddles").WithSummary($"Huddles that run, at most {HuddleAdministration.PageSize}")
            .WithDescription("Where each runs and how many are in it; never who.")
            .Produces<HuddleListAnswer>();
        api.MapPost("/huddles/{id:guid}/end", EndAsync).WithName("AdminEndHuddle").WithSummary("End a huddle for everybody")
            .WithDescription("Everybody in it is disconnected; its conversation gets the history entry. Ending one that is over changes nothing.")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> ListAsync(HuddleAdministration huddles, CancellationToken cancellationToken) =>
        TypedResults.Ok(new HuddleListAnswer(await huddles.RunningAsync(cancellationToken).ConfigureAwait(false)));

    private static async Task<IResult> EndAsync(Guid id, HuddleAdministration huddles, HttpContext context, CancellationToken cancellationToken) =>
        await huddles.EndAsync(context.Actor(), id, cancellationToken).ConfigureAwait(false)
            ? TypedResults.NoContent()
            : Problems.Create(StatusCodes.Status404NotFound, Problems.HuddleNotFound, "There is no such huddle.");
}
