using Meety.Nexus.Server.Meetings;
using Meety.Nexus.Server.Storage;
using Microsoft.Extensions.Options;

namespace Meety.Nexus.Server.Huddles;

public static class HuddleRegistration
{
    /// <summary>Huddles: their changes, joining, and keeping them in step with their meetings. Needs the meetings and messaging.</summary>
    public static void AddHuddles(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<HuddleOptions>().Bind(configuration.GetSection(HuddleOptions.SectionName)).ValidateDataAnnotations();
        services.AddSingleton<HuddleService>();
        services.AddSingleton<HuddleJoining>();
        services.AddSingleton<HuddleGuests>();
        services.AddSingleton<HuddleMeetings>();
        services.AddSingleton<HuddleReadings>();
        services.AddSingleton<INotifier>(provider => provider.GetRequiredService<HuddleReadings>());
        services.AddSingleton<IMeetingFollower, HuddleFollower>();
        services.AddHostedService<HuddleWatcher>();
    }

    /// <summary>Reads the settings, so that wrong ones stop the server at its start.</summary>
    public static void CheckHuddleSettings(this IServiceProvider services) => _ = services.GetRequiredService<IOptions<HuddleOptions>>().Value;
}
