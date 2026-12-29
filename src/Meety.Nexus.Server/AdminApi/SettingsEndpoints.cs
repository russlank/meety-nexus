using Meety.Nexus.Server.Administration;

namespace Meety.Nexus.Server.AdminApi;

/// <summary>What administrators decide for the whole installation.</summary>
public static class SettingsEndpoints
{
    internal static void MapSettingsEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/settings", async (InstallationDefaults defaults, CancellationToken cancellationToken) =>
                TypedResults.Ok(await defaults.GetAsync(cancellationToken).ConfigureAwait(false)))
            .WithName("InstallationSettings").WithSummary("The defaults of the installation");
        api.MapPut("/settings", async (InstallationSettingsChange wanted, InstallationDefaults defaults, HttpContext context) =>
                TypedResults.Ok(await defaults.ChangeAsync(context.Actor(), wanted, context.RequestAborted).ConfigureAwait(false)))
            .WithName("ChangeInstallationSettings").WithSummary("Change the defaults of the installation")
            .WithDescription("Only what is named changes. The defaults for new users apply to accounts made from now on; existing accounts "
                + "keep their own choices.");
    }
}
