using Meety.Nexus.Server.Accounts;
using Meety.Nexus.Server.Calls;
using Meety.Nexus.Server.Hosting;
using Meety.Nexus.Server.Huddles;
using Meety.Nexus.Server.Meetings;
using Meety.Nexus.Server.Messaging;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Meety.Nexus.Server.ClientApi;

/// <summary>The limits of the Client API.</summary>
internal static class ClientLimits
{
    public const string Enrolment = "enrolment";
    public const string Codes = "codes";
    public const string Search = "search";
    public const string Calls = "calls";
    public const string MediaCredentials = "media-credentials";
    public const string Meetings = "meetings";
    public const string Conversations = "conversations";
    public const string Messages = "messages";
    public const string Typing = "typing";
    public const string Reactions = "reactions";
    public const string Uploads = "uploads";
    public const string Hooks = "hooks";
    public const string Huddles = "huddles";
    public const string GuestLinks = "guest-links";
    public const string Guests = "guests";

    /// <summary>Clients tell every few seconds while the user types; more is of no use to anybody.</summary>
    private const int TypingPerMinute = 40;

    /// <summary>Enough for somebody who clicks through emoji; each one is a change for all members.</summary>
    private const int ReactionsPerMinute = 60;

    /// <summary>Requests to webhook addresses from one network, before the token is looked at: programs of many webhooks
    /// may share a network; each webhook has its own limit.</summary>
    private const int HooksPerMinute = 600;

    /// <summary>Each request asks Meety, so a client that repeats without a pause must not keep it busy.</summary>
    private const int MediaCredentialsPerMinute = 30;
    private const int GuestLinksPerMinute = 30;
    private const int GuestsPerMinute = 10;

    public static void AddClientLimits(this IServiceCollection services) => services.Configure<RateLimiterOptions>(limiter =>
    {
        limiter.AddPolicy(Enrolment, context => RequestLimits.PerMinute(
            RequestLimits.Network(context.Connection.RemoteIpAddress), Settings(context).EnrolmentsPerMinute));
        limiter.AddPolicy(Codes, context => RequestLimits.PerMinute(context.Device().User.Id, Settings(context).CodesPerMinute));
        limiter.AddPolicy(Search, context => RequestLimits.PerMinute(context.Device().User.Id, Settings(context).SearchesPerMinute));
        limiter.AddPolicy(Calls, context => RequestLimits.PerMinute(
            context.Device().User.Id, context.RequestServices.GetRequiredService<IOptions<CallOptions>>().Value.StartsPerMinute));
        limiter.AddPolicy(MediaCredentials, context => RequestLimits.PerMinute(context.Device().User.Id, MediaCredentialsPerMinute));
        limiter.AddPolicy(Meetings, context => RequestLimits.Per(
            TimeSpan.FromHours(1), context.Device().User.Id, context.RequestServices.GetRequiredService<IOptions<MeetingOptions>>().Value.PerHour));
        limiter.AddPolicy(Conversations, context => RequestLimits.Per(TimeSpan.FromHours(1), context.Device().User.Id, Messaging(context).ConversationsPerHour));
        limiter.AddPolicy(Messages, context => RequestLimits.PerMinute(context.Device().User.Id, Messaging(context).MessagesPerMinute));
        limiter.AddPolicy(Typing, context => RequestLimits.PerMinute(context.Device().User.Id, TypingPerMinute));
        limiter.AddPolicy(Reactions, context => RequestLimits.PerMinute(context.Device().User.Id, ReactionsPerMinute));
        limiter.AddPolicy(Huddles, context => RequestLimits.PerMinute(
            context.Device().User.Id, context.RequestServices.GetRequiredService<IOptions<HuddleOptions>>().Value.StartsPerMinute));
        limiter.AddPolicy(GuestLinks, context => RequestLimits.PerMinute(context.Device().User.Id, GuestLinksPerMinute));
        limiter.AddPolicy(Guests, context => RequestLimits.PerMinute(RequestLimits.Network(context.Connection.RemoteIpAddress), GuestsPerMinute));
        limiter.AddPolicy(Hooks, context => RequestLimits.PerMinute(RequestLimits.Network(context.Connection.RemoteIpAddress), HooksPerMinute));
        limiter.AddPolicy(Uploads, context => RequestLimits.PerMinute(
            context.Device().User.Id, context.RequestServices.GetRequiredService<IOptions<AttachmentOptions>>().Value.UploadsPerMinute));
    });

    private static MessagingOptions Messaging(HttpContext context) =>
        context.RequestServices.GetRequiredService<IOptions<MessagingOptions>>().Value;

    private static AccountOptions Settings(HttpContext context) => context.RequestServices.GetRequiredService<IOptions<AccountOptions>>().Value;
}
