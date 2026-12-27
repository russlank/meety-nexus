using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Meety.Nexus.Server.Hosting;
using Meety.Nexus.Server.Meetings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Meety.Nexus.IntegrationTests;

/// <summary>Huddles: members of a group or channel start, join and leave them without ringing; one at a time; they end when
/// empty, by an owner or with their channel; removed members are disconnected; the history keeps an entry; members who want
/// all messages hear of a start quietly.</summary>
public sealed class HuddleTests(PostgresServer postgres) : IAsyncLifetime
{
    private const string Secret = "notification-secret-that-no-log-contains-0123";
    private const string KeyId = "k1";

    private FakeMeety _meety = null!;

    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _meety = await FakeMeety.StartAsync();

    public ValueTask DisposeAsync() => _meety.DisposeAsync();

    [Fact]
    public async Task TwoStartAtOnce_OneHuddle_AndASecondDeviceEntersQuietly()
    {
        await using Scene scene = await SceneAsync();
        Guid group = await GroupAsync(scene);
        Accounts.Answer[] started = await Task.WhenAll(StartAsync(scene.Alice, group), StartAsync(scene.Bob, group));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Created], started.Select(answer => answer.Status).Order());
        Guid huddle = started[0].Body.GetProperty("id").GetGuid();
        Assert.Equal(huddle, started[1].Body.GetProperty("id").GetGuid());
        Assert.Single(_meety.Requests, request => request.Contains("huddle:", StringComparison.Ordinal)
            && request.Contains("\"departureTimeoutSeconds\":30", StringComparison.Ordinal) && request.Contains("\"access\":\"restricted\"", StringComparison.Ordinal));
        Assert.Equal(1L, await scene.CountAsync("huddles"));

        // Nobody rings; the conversation shows it to its members.
        JsonElement listed = Assert.Single((await scene.Carol.GetAsync("/api/v1/conversations")).Body.GetProperty("conversations").EnumerateArray());
        Assert.Equal(("running", 0, false), (listed.GetProperty("activeHuddle").GetProperty("state").GetString(),
            listed.GetProperty("activeHuddle").GetProperty("count").GetInt32(), listed.GetProperty("activeHuddle").GetProperty("youAreIn").GetBoolean()));
        Assert.Equal(JsonValueKind.Null, (await scene.Carol.GetAsync("/api/v1/calls/current")).Body.GetProperty("current").ValueKind);

        Accounts.Answer phone = await scene.Bob.PostAsync($"/api/v1/huddles/{huddle}/join", new { });
        Assert.Equal((HttpStatusCode.OK, false), (phone.Status, phone.Body.GetProperty("alsoElsewhere").GetBoolean()));
        Assert.Contains("\"microphone\":true", _meety.CredentialRequests.Last(), StringComparison.Ordinal);
        await PresentAsync(scene, huddle, scene.Bob);
        await scene.Server.UntilAsync(async () => (await HuddleOfAsync(scene.Bob, group)).GetProperty("youAreIn").GetBoolean());

        Device laptop = await scene.SecondDeviceAsync("bob", scene.Bob);
        Accounts.Answer second = await laptop.PostAsync($"/api/v1/huddles/{huddle}/join", new { });
        Assert.Equal((HttpStatusCode.OK, true), (second.Status, second.Body.GetProperty("alsoElsewhere").GetBoolean()));
        Assert.Contains("\"sound\":false", _meety.CredentialRequests.Last(), StringComparison.Ordinal);
        JsonElement view = await HuddleOfAsync(scene.Alice, group);
        Assert.Equal((1, scene.Bob.User, false), (view.GetProperty("count").GetInt32(), view.GetProperty("people")[0].GetGuid(), view.GetProperty("youAreIn").GetBoolean()));
    }

    [Fact]
    public async Task OnlyInGroupsAndOpenChannels_ForMembers()
    {
        await using Scene scene = await SceneAsync();
        Guid direct = (await scene.Alice.PostAsync("/api/v1/conversations", new { kind = "direct", with = scene.Bob.User })).Body.GetProperty("id").GetGuid();
        Assert.Equal((HttpStatusCode.Conflict, Problems.DirectConversation), Of(await StartAsync(scene.Alice, direct)));

        Guid channel = (await scene.Alice.PostAsync("/api/v1/channels", new { name = "Old", visibility = "public" })).Body.GetProperty("id").GetGuid();
        Assert.Equal((HttpStatusCode.NotFound, Problems.ConversationNotFound), Of(await StartAsync(scene.Carol, channel)));
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Alice.PutAsync($"/api/v1/channels/{channel}/archived", new { archived = true })).Status);
        Assert.Equal((HttpStatusCode.Conflict, Problems.ChannelArchived), Of(await StartAsync(scene.Alice, channel)));

        Guid group = await GroupAsync(scene, carol: false);
        Guid huddle = (await StartAsync(scene.Alice, group)).Body.GetProperty("id").GetGuid();
        Assert.Equal((HttpStatusCode.NotFound, Problems.HuddleNotFound), Of(await scene.Carol.PostAsync($"/api/v1/huddles/{huddle}/join", new { })));
        Assert.Equal((HttpStatusCode.NotFound, Problems.HuddleNotFound), Of(await scene.Alice.PostAsync($"/api/v1/huddles/{Guid.NewGuid()}/join", new { })));
        Assert.DoesNotContain(_meety.Requests, request => !request.Contains($"huddle:{huddle:N}", StringComparison.Ordinal));

        await using Scene off = await SceneAsync(huddles: false);
        Assert.Equal((HttpStatusCode.Forbidden, Problems.HuddlesOff), Of(await StartAsync(off.Alice, await GroupAsync(off))));
    }

    [Fact]
    public async Task WhenEmpty_ItEnds_WithAHistoryEntryThatIsNotUnread()
    {
        await using Scene scene = await SceneAsync();
        Guid group = await GroupAsync(scene);
        Guid huddle = (await StartAsync(scene.Alice, group)).Body.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await scene.Bob.PostAsync($"/api/v1/huddles/{huddle}/join", new { })).Status);
        await PresentAsync(scene, huddle, scene.Bob);
        await scene.Server.UntilAsync(async () => (await HuddleOfAsync(scene.Alice, group)).GetProperty("count").GetInt32() == 1);

        // Another occurrence changes nothing; the huddle's own ends it.
        Assert.Equal(HttpStatusCode.NoContent, await NotifyAsync(scene, Ended(huddle, "o_other", "n_1")));
        Assert.Equal(JsonValueKind.Object, (await HuddleOfAsync(scene.Alice, group)).ValueKind);
        Assert.Equal(HttpStatusCode.NoContent, await NotifyAsync(scene, Ended(huddle, _meety.Meetings[Reference(huddle)], "n_2")));
        await scene.Server.UntilAsync(async () => (await HuddleOfAsync(scene.Alice, group)).ValueKind is JsonValueKind.Null);

        JsonElement entry = Assert.Single((await scene.Carol.GetAsync($"/api/v1/conversations/{group}/messages")).Body.GetProperty("messages").EnumerateArray());
        Assert.Equal(("huddle", JsonValueKind.Null, JsonValueKind.Null), (entry.GetProperty("kind").GetString(), entry.GetProperty("text").ValueKind, entry.GetProperty("author").ValueKind));
        JsonElement told = entry.GetProperty("huddle");
        Assert.Equal((huddle, 1, scene.Alice.User), (told.GetProperty("id").GetGuid(), told.GetProperty("people").GetInt32(), told.GetProperty("startedBy").GetProperty("id").GetGuid()));
        JsonElement carols = Assert.Single((await scene.Carol.GetAsync("/api/v1/conversations")).Body.GetProperty("conversations").EnumerateArray());
        Assert.Equal(0, carols.GetProperty("unread").GetInt32());
        Assert.Equal(0L, await scene.CountAsync("huddle_people"));
        Assert.DoesNotContain(_meety.Ends, end => end.Contains(Reference(huddle), StringComparison.Ordinal)); // Meety said that it is over.

        // Joining never starts a new one.
        Assert.Equal((HttpStatusCode.Conflict, Problems.HuddleOver), Of(await scene.Bob.PostAsync($"/api/v1/huddles/{huddle}/join", new { })));
        Assert.Equal(HttpStatusCode.Created, (await StartAsync(scene.Bob, group)).Status);
    }

    [Fact]
    public async Task OwnersEndItForEverybody_AndArchivingEndsIt()
    {
        await using Scene scene = await SceneAsync();
        Guid group = await GroupAsync(scene);
        Guid huddle = (await StartAsync(scene.Bob, group)).Body.GetProperty("id").GetGuid();
        Assert.Equal((HttpStatusCode.Conflict, Problems.OwnersOnly), Of(await scene.Bob.PostAsync($"/api/v1/huddles/{huddle}/end", new { })));
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Alice.PostAsync($"/api/v1/huddles/{huddle}/end", new { })).Status);
        await scene.Server.UntilAsync(() => _meety.Ends.Any(end => end.Contains($"DELETE /integration/v1/meetings/{Reference(huddle)}?", StringComparison.Ordinal)));
        Assert.Equal((HttpStatusCode.Conflict, Problems.HuddleOver), Of(await scene.Alice.PostAsync($"/api/v1/huddles/{huddle}/end", new { })));
        Assert.Equal("ended", await PostgresServer.ReadAsync<string>(scene.Connection, $"SELECT end_reason FROM huddles WHERE id = '{huddle}'"));

        Guid channel = (await scene.Alice.PostAsync("/api/v1/channels", new { name = "Daily", visibility = "public" })).Body.GetProperty("id").GetGuid();
        Guid daily = (await StartAsync(scene.Alice, channel)).Body.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Alice.PutAsync($"/api/v1/channels/{channel}/archived", new { archived = true })).Status);
        Assert.Equal("closed", await PostgresServer.ReadAsync<string>(scene.Connection, $"SELECT end_reason FROM huddles WHERE id = '{daily}'"));
        await scene.Server.UntilAsync(() => _meety.Ends.Any(end => end.Contains(Reference(daily), StringComparison.Ordinal)));
    }

    [Fact]
    public async Task RemovedMember_IsDisconnected_AndGetsNoAdmission()
    {
        await using Scene scene = await SceneAsync();
        Guid group = await GroupAsync(scene);
        Guid huddle = (await StartAsync(scene.Alice, group)).Body.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await scene.Carol.PostAsync($"/api/v1/huddles/{huddle}/join", new { })).Status);
        await PresentAsync(scene, huddle, scene.Carol);
        await scene.Server.UntilAsync(async () => (await HuddleOfAsync(scene.Alice, group)).GetProperty("count").GetInt32() == 1);

        Assert.Equal(HttpStatusCode.NoContent, (await scene.Alice.DeleteAsync($"/api/v1/conversations/{group}/members/{scene.Carol.User}")).Status);
        await scene.Server.UntilAsync(() => _meety.Ends.Any(end => end.Contains("/connections/c_carol", StringComparison.Ordinal)));
        Assert.Equal((HttpStatusCode.NotFound, Problems.HuddleNotFound), Of(await scene.Carol.PostAsync($"/api/v1/huddles/{huddle}/join", new { })));
        Assert.Equal(JsonValueKind.Object, (await HuddleOfAsync(scene.Alice, group)).ValueKind); // The others go on.
    }

    /// <summary>Meety fails to disconnect a removed member: a later reading tries again, and they never count as a guest.</summary>
    [Fact]
    public async Task RemovedMember_DisconnectionFails_IsTriedAgain_AndIsNoGuest()
    {
        await using Scene scene = await SceneAsync();
        Guid group = await GroupAsync(scene);
        Guid huddle = (await StartAsync(scene.Alice, group)).Body.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await scene.Carol.PostAsync($"/api/v1/huddles/{huddle}/join", new { })).Status);
        await PresentAsync(scene, huddle, scene.Carol);
        await scene.Server.UntilAsync(async () => (await HuddleOfAsync(scene.Alice, group)).GetProperty("count").GetInt32() == 1);

        _meety.AnswerEnd = FakeMeety.Problem(StatusCodes.Status503ServiceUnavailable, null);
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Alice.DeleteAsync($"/api/v1/conversations/{group}/members/{scene.Carol.User}")).Status);
        await scene.Server.UntilAsync(() => Disconnections() == 1);
        await scene.Server.UntilAsync(async () => (await HuddleOfAsync(scene.Alice, group)).GetProperty("count").GetInt32() == 0);
        Assert.Equal(0, (await HuddleOfAsync(scene.Alice, group)).GetProperty("guests").GetInt32());

        // Still listed: asked again after a while, without a new hint.
        scene.Clock.Forward(TimeSpan.FromSeconds(16));
        await scene.Server.UntilAsync(() => Disconnections() == 2);
        Assert.Equal(0, (await HuddleOfAsync(scene.Alice, group)).GetProperty("guests").GetInt32());

        int Disconnections() => _meety.Ends.Count(end => end.Contains("/connections/c_carol", StringComparison.Ordinal));
    }

    /// <summary>A hint whose reading failed is not lost: once Meety answers again, the huddle is read without a new one.</summary>
    [Fact]
    public async Task Hint_ReadingFails_IsKeptUntilMeetyAnswers()
    {
        await using Scene scene = await SceneAsync();
        Guid group = await GroupAsync(scene);
        Guid huddle = (await StartAsync(scene.Alice, group)).Body.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await scene.Bob.PostAsync($"/api/v1/huddles/{huddle}/join", new { })).Status);

        _meety.AnswerQuestion = FakeMeety.Problem(StatusCodes.Status503ServiceUnavailable, null);
        int before = _meety.Questions.Count;
        await PresentAsync(scene, huddle, scene.Bob);
        await scene.Server.UntilAsync(() => _meety.Questions.Count > before);
        Assert.Equal(0, (await HuddleOfAsync(scene.Alice, group)).GetProperty("count").GetInt32());

        _meety.AnswerQuestion = null;
        scene.Clock.Forward(TimeSpan.FromSeconds(16));
        await scene.Server.UntilAsync(async () => (await HuddleOfAsync(scene.Alice, group)).GetProperty("count").GetInt32() == 1);
    }

    [Fact]
    public async Task MembersWhoGetNotifications_HearOfTheStart_OthersNot()
    {
        await using Scene scene = await SceneAsync();
        Guid group = await GroupAsync(scene);
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Bob.PutAsync($"/api/v1/conversations/{group}/notifications", new { level = "mentions" })).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Carol.PutAsync($"/api/v1/conversations/{group}/notifications", new { level = "nothing" })).Status);
        Guid huddle = (await StartAsync(scene.Alice, group)).Body.GetProperty("id").GetGuid();

        JsonElement told = Assert.Single((await scene.Bob.GetAsync("/api/v1/devices/current/news")).Body.GetProperty("huddles").EnumerateArray());
        Assert.Equal((huddle, group, "group", "Alice Ahl"), (told.GetProperty("id").GetGuid(), told.GetProperty("conversation").GetGuid(),
            told.GetProperty("kind").GetString(), told.GetProperty("startedBy").GetString()));
        Assert.Empty((await scene.Carol.GetAsync("/api/v1/devices/current/news")).Body.GetProperty("huddles").EnumerateArray());
        Assert.Empty((await scene.Alice.GetAsync("/api/v1/devices/current/news")).Body.GetProperty("huddles").EnumerateArray());

        // Once in it, nothing more to tell.
        Assert.Equal(HttpStatusCode.OK, (await scene.Bob.PostAsync($"/api/v1/huddles/{huddle}/join", new { })).Status);
        await PresentAsync(scene, huddle, scene.Bob);
        await scene.Server.UntilAsync(async () =>
            (await scene.Bob.GetAsync("/api/v1/devices/current/news")).Body.GetProperty("huddles").GetArrayLength() == 0);
    }

    private static string Reference(Guid huddle) => $"huddle:{huddle:N}";

    private static Task<Accounts.Answer> StartAsync(Device device, Guid conversation) =>
        device.PostAsync($"/api/v1/conversations/{conversation}/huddle", new { });

    private static async Task<JsonElement> HuddleOfAsync(Device device, Guid conversation) =>
        (await device.GetAsync($"/api/v1/conversations/{conversation}")).Body.GetProperty("activeHuddle");

    /// <summary>The user is in the meeting with one connection, and Meety says that somebody came.</summary>
    private async Task PresentAsync(Scene scene, Guid huddle, Device who)
    {
        string participant = FakeMeety.ParticipantOf(who.User.ToString("N"));
        string name = who == scene.Carol ? "carol" : who == scene.Bob ? "bob" : "alice";
        _meety.Connections[Reference(huddle)] = [new { participant, connection = $"c_{name}", joinedAt = DateTimeOffset.UnixEpoch }];
        Assert.Equal(HttpStatusCode.NoContent, await NotifyAsync(scene,
            $$"""{"id":"{{Guid.NewGuid():N}}","type":"connection.joined","occurredAt":"2027-01-01T00:00:00Z","meeting":"{{Reference(huddle)}}","occurrence":"o_x","participant":"{{participant}}","connection":"c_{{name}}"}"""));
    }

    private static string Ended(Guid huddle, string occurrence, string id) =>
        $$"""{"id":"{{id}}","type":"meeting.ended","occurredAt":"2027-01-01T00:00:00Z","meeting":"{{Reference(huddle)}}","occurrence":"{{occurrence}}","reason":"idle"}""";

    private static async Task<HttpStatusCode> NotifyAsync(Scene scene, string body)
    {
        long seconds = scene.Clock.GetUtcNow().ToUnixTimeSeconds();
        byte[] mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), Encoding.UTF8.GetBytes($"{seconds}.{body}"));
        using HttpRequestMessage request = new(HttpMethod.Post, new Uri(MeetyNotificationEndpoints.Path, UriKind.Relative))
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation(MeetyNotifications.SignatureHeader, $"t={seconds},k={KeyId},v1={Convert.ToHexStringLower(mac)}");
        using HttpResponseMessage response = await scene.Server.Client.SendAsync(request, Cancelled);
        return response.StatusCode;
    }

    private static async Task<Guid> GroupAsync(Scene scene, bool carol = true)
    {
        Guid[] members = carol ? [scene.Bob.User, scene.Carol.User] : [scene.Bob.User];
        return (await scene.Alice.PostAsync("/api/v1/conversations", new { kind = "group", name = "Team", members })).Body.GetProperty("id").GetGuid();
    }

    private static (HttpStatusCode, string?) Of(Accounts.Answer answer) => (answer.Status, answer.Type);

    private async Task<Scene> SceneAsync(bool huddles = true) =>
        await Scene.CreateAsync(await postgres.CreateDatabaseAsync(), builder =>
        {
            _meety.Configure(builder);
            builder.Configuration.AddInMemoryCollection([
                new("Nexus:Meety:NotificationSecret", Secret), new("Nexus:Meety:NotificationKeyId", KeyId),
                new("Nexus:Huddles:Enabled", huddles ? "true" : "false")]);

            // Only what a notification or a change asks for.
            builder.Services.AddSingleton(new WatchTimes { Between = TimeSpan.FromHours(1) });
            builder.Services.AddSingleton(new CleanupTimes { Between = TimeSpan.FromHours(1) });
            builder.Services.AddSingleton(new MeetingEndTimes { Round = TimeSpan.FromMilliseconds(200) });
        });
}
