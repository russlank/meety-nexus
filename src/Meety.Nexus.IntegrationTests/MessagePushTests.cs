using System.Net;
using System.Text.Json;
using Meety.Nexus.Server.Notifications;
using Meety.Nexus.Server.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Meety.Nexus.IntegrationTests;

/// <summary>Waking devices for new messages: after a delay, once per conversation until it is read, never for the own
/// messages, and only for users who want it. The rounds run by hand, on a clock that is ahead by more than the delay.</summary>
public sealed class MessagePushTests(PostgresServer postgres)
{
    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NewMessages_WakeOncePerConversation_UntilRead_AndTheDeviceAsksWhatIsNew()
    {
        TokenProvider tokens = new();
        await using Scene scene = await SceneAsync(tokens);
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Bob.PutAsync("/api/v1/devices/current/notifications/test-token", new { registration = new { token = "bob" } })).Status);
        Guid direct = (await scene.Alice.PostAsync("/api/v1/conversations", new { kind = "direct", with = scene.Bob.User })).Body.GetProperty("id").GetGuid();
        Round round = Rounds(scene, ahead: TimeSpan.FromSeconds(40));

        await round(); // Nothing yet.
        await SendAsync(scene.Alice, direct, "Hello");
        await round();
        Assert.Equal("bob", Assert.Single(tokens.Sent).Registration);
        Assert.Equal(TimeSpan.FromHours(1), tokens.Sent.Single().TimeToLive);

        await SendAsync(scene.Alice, direct, "Are you there?");
        await round();
        Assert.Single(tokens.Sent);
        JsonElement news = Assert.Single((await scene.Bob.GetAsync("/api/v1/devices/current/news")).Body.GetProperty("conversations").EnumerateArray());
        Assert.Equal((direct, "direct", 2), (news.GetProperty("id").GetGuid(), news.GetProperty("kind").GetString(), news.GetProperty("count").GetInt32()));
        Assert.Equal("Alice Ahl", news.GetProperty("sender").GetString());
        Assert.False(news.TryGetProperty("text", out _));

        // Answered on another device, which reads the conversation: the next message wakes again.
        await SendAsync(scene.Bob, direct, "Yes");
        Assert.Empty((await scene.Bob.GetAsync("/api/v1/devices/current/news")).Body.GetProperty("conversations").EnumerateArray());
        await SendAsync(scene.Alice, direct, "Later");
        await round();
        Assert.Equal(2, tokens.Sent.Count);

        // Switched off by the user.
        Assert.True((await scene.Bob.GetAsync("/api/v1/account")).Body.GetProperty("notifiesMessages").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Bob.PatchAsync("/api/v1/account", new { notifiesMessages = false })).Status);
        Assert.False((await scene.Bob.GetAsync("/api/v1/account")).Body.GetProperty("notifiesMessages").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Bob.PutAsync($"/api/v1/conversations/{direct}/read", new { upTo = 4 })).Status);
        await SendAsync(scene.Alice, direct, "Quiet now");
        await round();
        Assert.Equal(2, tokens.Sent.Count);
    }

    [Fact]
    public async Task ConnectedDevice_IsNotWoken_AndHasNothingNew()
    {
        TokenProvider tokens = new();
        await using Scene scene = await SceneAsync(tokens);
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Bob.PutAsync("/api/v1/devices/current/notifications/test-token", new { registration = new { token = "bob" } })).Status);
        Guid direct = (await scene.Alice.PostAsync("/api/v1/conversations", new { kind = "direct", with = scene.Bob.User })).Body.GetProperty("id").GetGuid();
        await using (Listener listening = await scene.Bob.ListenAsync())
        {
            await SendAsync(scene.Alice, direct, "Hello");
            await Rounds(scene, ahead: TimeSpan.FromSeconds(40))();
            Assert.Empty(tokens.Sent);
            Assert.Empty((await scene.Bob.GetAsync("/api/v1/devices/current/news")).Body.GetProperty("conversations").EnumerateArray());
        }
    }

    [Fact]
    public async Task Replies_CountOnlyInTheOwnThreads()
    {
        TokenProvider tokens = new();
        await using Scene scene = await SceneAsync(tokens);
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Bob.PutAsync("/api/v1/devices/current/notifications/test-token", new { registration = new { token = "bob" } })).Status);
        Guid group = (await scene.Alice.PostAsync("/api/v1/conversations", new { kind = "group", name = "Team", members = new[] { scene.Bob.User, scene.Carol.User } }))
            .Body.GetProperty("id").GetGuid();
        Guid bobs = await SendAsync(scene.Bob, group, "Lunch?");
        Guid alices = await SendAsync(scene.Alice, group, "Meeting at 3");
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Bob.PutAsync($"/api/v1/conversations/{group}/read", new { upTo = 2 })).Status);
        Round round = Rounds(scene, ahead: TimeSpan.FromSeconds(40));

        await SendAsync(scene.Carol, group, "Fine", alices);
        await round();
        Assert.Empty(tokens.Sent);
        Assert.Empty((await scene.Bob.GetAsync("/api/v1/devices/current/news")).Body.GetProperty("conversations").EnumerateArray());

        await SendAsync(scene.Carol, group, "Yes, at 12", bobs);
        await round();
        Assert.Single(tokens.Sent);
        JsonElement news = Assert.Single((await scene.Bob.GetAsync("/api/v1/devices/current/news")).Body.GetProperty("conversations").EnumerateArray());
        Assert.Equal(("group", "Carol", 1), (news.GetProperty("kind").GetString(), news.GetProperty("sender").GetString()?.Split(' ')[0], news.GetProperty("count").GetInt32()));
    }

    [Fact]
    public async Task Levels_ChooseWhatWakes_MentionsByNameOrEverybody()
    {
        TokenProvider tokens = new();
        await using Scene scene = await SceneAsync(tokens);
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Bob.PutAsync("/api/v1/devices/current/notifications/test-token", new { registration = new { token = "bob" } })).Status);
        Guid group = (await scene.Alice.PostAsync("/api/v1/conversations", new { kind = "group", name = "Team", members = new[] { scene.Bob.User, scene.Carol.User } }))
            .Body.GetProperty("id").GetGuid();
        Assert.Equal("all", (await scene.Bob.GetAsync($"/api/v1/conversations/{group}")).Body.GetProperty("notify").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await scene.Bob.PutAsync($"/api/v1/conversations/{group}/notifications", new { level = "loud" })).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Bob.PutAsync($"/api/v1/conversations/{group}/notifications", new { level = "mentions" })).Status);
        JsonElement listed = Assert.Single((await scene.Bob.GetAsync("/api/v1/conversations")).Body.GetProperty("conversations").EnumerateArray());
        Assert.Equal("mentions", listed.GetProperty("notify").GetString());
        Round round = Rounds(scene, ahead: TimeSpan.FromSeconds(40));

        // Neither in code nor as part of an address, and @channel only counts in channels.
        await SendAsync(scene.Alice, group, "Mail bob@example.com, run `@bob`, tell @channel");
        await round();
        Assert.Empty(tokens.Sent);
        Assert.Empty((await scene.Bob.GetAsync("/api/v1/devices/current/news")).Body.GetProperty("conversations").EnumerateArray());

        // A mention added by an edit counts too.
        Guid edited = await SendAsync(scene.Alice, group, "Who reads this?");
        Assert.Equal(HttpStatusCode.OK, (await scene.Alice.PatchAsync($"/api/v1/conversations/{group}/messages/{edited}", new { text = "Who reads this, @Bob?", expectedContentRevision = 1 })).Status);
        await round();
        Assert.Single(tokens.Sent);
        Assert.Equal(1, Assert.Single((await scene.Bob.GetAsync("/api/v1/devices/current/news")).Body.GetProperty("conversations").EnumerateArray())
            .GetProperty("count").GetInt32());

        // Nothing: not even a mention.
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Bob.PutAsync($"/api/v1/conversations/{group}/read", new { upTo = 2 })).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Bob.PutAsync($"/api/v1/conversations/{group}/notifications", new { level = "nothing" })).Status);
        await SendAsync(scene.Carol, group, "@bob, lunch?");
        await round();
        Assert.Single(tokens.Sent);

        // In a channel, members begin with mentions, and @channel mentions them all.
        Guid channel = (await scene.Alice.PostAsync("/api/v1/channels", new { name = "news", visibility = "public" })).Body.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Bob.PostAsync($"/api/v1/channels/{channel}/membership", new { })).Status);
        Assert.Equal("mentions", (await scene.Bob.GetAsync($"/api/v1/conversations/{channel}")).Body.GetProperty("notify").GetString());
        await SendAsync(scene.Alice, channel, "Release today");
        await round();
        Assert.Single(tokens.Sent);
        await SendAsync(scene.Alice, channel, "@channel: release today");
        await round();
        Assert.Equal(2, tokens.Sent.Count);
    }

    private delegate Task Round();

    private static Round Rounds(Scene scene, TimeSpan ahead)
    {
        TimeProvider later = new Ahead(ahead);
        IServiceProvider services = scene.Server.Services;
        MessageNews news = ActivatorUtilities.CreateInstance<MessageNews>(services, later);
        MessageWakeWorker worker = ActivatorUtilities.CreateInstance<MessageWakeWorker>(services, news, later);
        return () => worker.LookAsync(services.GetRequiredService<DatabaseOwner>().Current!, Cancelled);
    }

    private static async Task<Guid> SendAsync(Device device, Guid conversation, string text, Guid? threadId = null)
    {
        Accounts.Answer sent = await device.PostAsync($"/api/v1/conversations/{conversation}/messages", new { requestId = Guid.NewGuid(), text, threadId });
        Assert.Equal(HttpStatusCode.Created, sent.Status);
        return sent.Body.GetProperty("id").GetGuid();
    }

    private async Task<Scene> SceneAsync(params INotificationProvider[] providers) =>
        await Scene.CreateAsync(await postgres.CreateDatabaseAsync(), builder =>
        {
            RunningServer.WithoutBackgroundWork(builder);
            RunningServer.Without(builder, typeof(MessageWakeWorker));
            foreach (INotificationProvider provider in providers)
            {
                builder.Services.AddSingleton(provider);
            }
        });

    private sealed class Ahead(TimeSpan by) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + by;
    }
}
