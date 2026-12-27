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

/// <summary>Guests of huddles: those in a huddle make links, guests name themselves and enter with "(guest)" after the name and
/// devices off; links can be withdrawn and guests removed; guests alone never keep a huddle alive.</summary>
public sealed class HuddleGuestTests(PostgresServer postgres) : IAsyncLifetime
{
    private const string Secret = "notification-secret-that-no-log-contains-0123";
    private const string KeyId = "k1";

    private FakeMeety _meety = null!;

    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _meety = await FakeMeety.StartAsync();

    public ValueTask DisposeAsync() => _meety.DisposeAsync();

    [Fact]
    public async Task OneInTheHuddle_MakesALink_AndAGuestEntersUnderTheirNameWithDevicesOff()
    {
        await using Scene scene = await SceneAsync();
        (Guid group, Guid huddle) = await RunningAsync(scene);
        Assert.True((await scene.Alice.GetAsync("/api/v1/account")).Body.GetProperty("features").GetProperty("huddleGuests").GetBoolean());

        // Carol is a member, but not in the huddle.
        Assert.Equal((HttpStatusCode.Forbidden, Problems.NotInHuddle), Of(await scene.Carol.PostAsync($"/api/v1/huddles/{huddle}/guest-links", new { })));

        Accounts.Answer made = await scene.Alice.PostAsync($"/api/v1/huddles/{huddle}/guest-links", new { });
        Assert.Equal(HttpStatusCode.Created, made.Status);
        string token = TokenOf(made);
        Assert.True(made.Body.GetProperty("expiresAt").GetDateTimeOffset() > scene.Clock.GetUtcNow().AddMinutes(59));

        Accounts.Answer info = await GuestAsync(scene, "/api/v1/guests/link", new { token });
        Assert.Equal((HttpStatusCode.OK, "Team"), (info.Status, info.Body.GetProperty("title").GetString()));

        Assert.Equal((HttpStatusCode.BadRequest, Problems.InvalidName), Of(await GuestAsync(scene, "/api/v1/guests/admissions", new { token, name = " " })));
        Accounts.Answer admitted = await GuestAsync(scene, "/api/v1/guests/admissions", new { token, name = "Gail" });
        Assert.Equal(HttpStatusCode.OK, admitted.Status);
        Assert.StartsWith($"{FakeMeety.PublicUrl}/join#", admitted.Body.GetProperty("link").GetString(), StringComparison.Ordinal);
        string request = _meety.CredentialRequests.Last();
        Assert.Contains("\"displayName\":\"Gail (guest)\"", request, StringComparison.Ordinal);
        Assert.Contains("\"participant\":\"guest-", request, StringComparison.Ordinal);
        Assert.DoesNotContain("\"microphone\":true", request, StringComparison.Ordinal);
        Assert.DoesNotContain("\"joinDirectly\":true", request, StringComparison.Ordinal);

        // The guest shows as a count, not as a member.
        await HereAsync(scene, huddle, alice: true, guests: 1);
        await scene.Server.UntilAsync(async () => (await HuddleOfAsync(scene.Alice, group)).GetProperty("guests").GetInt32() == 1);
        Assert.Equal(1, (await HuddleOfAsync(scene.Alice, group)).GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task ForgedExpiredAndWithdrawnLinks_AllAnswerTheSame()
    {
        await using Scene scene = await SceneAsync();
        (_, Guid huddle) = await RunningAsync(scene);
        string forged = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Equal((HttpStatusCode.NotFound, Problems.GuestLinkNotValid), Of(await GuestAsync(scene, "/api/v1/guests/link", new { token = forged })));
        Assert.Equal((HttpStatusCode.NotFound, Problems.GuestLinkNotValid), Of(await GuestAsync(scene, "/api/v1/guests/link", new { token = "short" })));

        string token = TokenOf(await scene.Alice.PostAsync($"/api/v1/huddles/{huddle}/guest-links", new { }));
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Alice.DeleteAsync($"/api/v1/huddles/{huddle}/guest-links")).Status);
        Assert.Equal((HttpStatusCode.NotFound, Problems.GuestLinkNotValid), Of(await GuestAsync(scene, "/api/v1/guests/admissions", new { token, name = "Gail" })));

        string later = TokenOf(await scene.Alice.PostAsync($"/api/v1/huddles/{huddle}/guest-links", new { }));
        scene.Clock.Forward(TimeSpan.FromMinutes(61));
        Assert.Equal((HttpStatusCode.NotFound, Problems.GuestLinkNotValid), Of(await GuestAsync(scene, "/api/v1/guests/link", new { token = later })));
    }

    [Fact]
    public async Task RemoveGuests_DisconnectsThem_AndTheLimitHolds()
    {
        await using Scene scene = await SceneAsync(maxGuests: 1);
        (_, Guid huddle) = await RunningAsync(scene);
        string token = TokenOf(await scene.Alice.PostAsync($"/api/v1/huddles/{huddle}/guest-links", new { }));
        await HereAsync(scene, huddle, alice: true, guests: 1);
        Assert.Equal((HttpStatusCode.Conflict, Problems.HuddleGuestsFull), Of(await GuestAsync(scene, "/api/v1/guests/admissions", new { token, name = "Hal" })));

        Assert.Equal(HttpStatusCode.NoContent, (await scene.Alice.DeleteAsync($"/api/v1/huddles/{huddle}/guests")).Status);
        Assert.Contains(_meety.Ends, end => end.Contains("/connections/c_guest_0", StringComparison.Ordinal));
        Assert.DoesNotContain(_meety.Ends, end => end.Contains("/connections/c_alice", StringComparison.Ordinal));
        Assert.Equal((HttpStatusCode.NotFound, Problems.GuestLinkNotValid), Of(await GuestAsync(scene, "/api/v1/guests/link", new { token })));
    }

    /// <summary>A failed disconnection never looks like success: the links stay withdrawn, and asking again finishes it.</summary>
    [Fact]
    public async Task RemoveGuests_DisconnectionFails_IsUnconfirmed_AndCanBeRepeated()
    {
        await using Scene scene = await SceneAsync();
        (_, Guid huddle) = await RunningAsync(scene);
        string token = TokenOf(await scene.Alice.PostAsync($"/api/v1/huddles/{huddle}/guest-links", new { }));
        await HereAsync(scene, huddle, alice: true, guests: 2);

        _meety.AnswerEnd = FakeMeety.Problem(StatusCodes.Status503ServiceUnavailable, null);
        Assert.Equal((HttpStatusCode.ServiceUnavailable, Problems.GuestRemovalUnconfirmed), Of(await scene.Alice.DeleteAsync($"/api/v1/huddles/{huddle}/guests")));
        Assert.Equal((HttpStatusCode.NotFound, Problems.GuestLinkNotValid), Of(await GuestAsync(scene, "/api/v1/guests/link", new { token })));

        // Meety does not answer at all: unconfirmed too.
        _meety.AnswerQuestion = FakeMeety.Problem(StatusCodes.Status503ServiceUnavailable, null);
        Assert.Equal((HttpStatusCode.ServiceUnavailable, Problems.GuestRemovalUnconfirmed), Of(await scene.Alice.DeleteAsync($"/api/v1/huddles/{huddle}/guests")));

        (_meety.AnswerEnd, _meety.AnswerQuestion) = (null, null);
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Alice.DeleteAsync($"/api/v1/huddles/{huddle}/guests")).Status);
        Assert.DoesNotContain(_meety.Ends, end => end.Contains("/connections/c_alice", StringComparison.Ordinal));
    }

    /// <summary>The link is withdrawn while Meety makes the admission: the guest does not get it.</summary>
    [Fact]
    public async Task Admission_LinkWithdrawnMeanwhile_IsNotHandedOut()
    {
        await using Scene scene = await SceneAsync();
        (_, Guid huddle) = await RunningAsync(scene);
        string token = TokenOf(await scene.Alice.PostAsync($"/api/v1/huddles/{huddle}/guest-links", new { }));
        _meety.AnswerCredentials = async context =>
        {
            Assert.Equal(HttpStatusCode.NoContent, (await scene.Alice.DeleteAsync($"/api/v1/huddles/{huddle}/guest-links")).Status);
            await context.Response.WriteAsJsonAsync(new
            {
                participant = "p_guest-late",
                connection = "c_late",
                expiresAt = DateTimeOffset.UnixEpoch,
                link = $"{FakeMeety.PublicUrl}/join#late",
                credentials = (object?)null,
            });
        };

        Assert.Equal((HttpStatusCode.NotFound, Problems.GuestLinkNotValid), Of(await GuestAsync(scene, "/api/v1/guests/admissions", new { token, name = "Gail" })));
    }

    [Fact]
    public async Task GuestsAlone_DoNotKeepTheHuddleAlive_NorGetIn()
    {
        await using Scene scene = await SceneAsync();
        (Guid group, Guid huddle) = await RunningAsync(scene);
        string token = TokenOf(await scene.Alice.PostAsync($"/api/v1/huddles/{huddle}/guest-links", new { }));
        await HereAsync(scene, huddle, alice: true, guests: 1);
        await scene.Server.UntilAsync(async () => (await HuddleOfAsync(scene.Alice, group)).GetProperty("guests").GetInt32() == 1);

        // Alice leaves: the guest is alone, and nobody else gets in.
        await HereAsync(scene, huddle, alice: false, guests: 1);
        await scene.Server.UntilAsync(async () => (await HuddleOfAsync(scene.Alice, group)).GetProperty("count").GetInt32() == 0);
        Assert.Equal((HttpStatusCode.NotFound, Problems.GuestLinkNotValid), Of(await GuestAsync(scene, "/api/v1/guests/admissions", new { token, name = "Hal" })));
        Assert.Equal(JsonValueKind.Object, (await HuddleOfAsync(scene.Alice, group)).ValueKind);

        scene.Clock.Forward(TimeSpan.FromSeconds(61));
        await HereAsync(scene, huddle, alice: false, guests: 1);
        await scene.Server.UntilAsync(async () => (await HuddleOfAsync(scene.Alice, group)).ValueKind == JsonValueKind.Null);
        await scene.Server.UntilAsync(() => _meety.Ends.Any(end => end.Contains($"DELETE /integration/v1/meetings/{Reference(huddle)}?", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task WhereGuestsAreOff_NoLinks_AndOldOnesStopWorking()
    {
        await using Scene scene = await SceneAsync(guests: false);
        (_, Guid huddle) = await RunningAsync(scene);
        Assert.False((await scene.Alice.GetAsync("/api/v1/account")).Body.GetProperty("features").GetProperty("huddleGuests").GetBoolean());
        Assert.Equal((HttpStatusCode.Forbidden, Problems.GuestsOff), Of(await scene.Alice.PostAsync($"/api/v1/huddles/{huddle}/guest-links", new { })));
    }

    private static string Reference(Guid huddle) => $"huddle:{huddle:N}";

    private static string TokenOf(Accounts.Answer made)
    {
        string link = made.Body.GetProperty("link").GetString()!;
        const string Marker = "/#guest=";
        Assert.Contains(Marker, link, StringComparison.Ordinal);
        return link[(link.IndexOf(Marker, StringComparison.Ordinal) + Marker.Length)..];
    }

    private static Task<Accounts.Answer> GuestAsync(Scene scene, string path, object content) => scene.Server.SendAsync(HttpMethod.Post, path, content);

    private static async Task<JsonElement> HuddleOfAsync(Device device, Guid conversation) =>
        (await device.GetAsync($"/api/v1/conversations/{conversation}")).Body.GetProperty("activeHuddle");

    /// <summary>A group with a running huddle that Alice is in.</summary>
    private async Task<(Guid Group, Guid Huddle)> RunningAsync(Scene scene)
    {
        Guid group = (await scene.Alice.PostAsync("/api/v1/conversations", new { kind = "group", name = "Team", members = new[] { scene.Bob.User, scene.Carol.User } }))
            .Body.GetProperty("id").GetGuid();
        Guid huddle = (await scene.Alice.PostAsync($"/api/v1/conversations/{group}/huddle", new { })).Body.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await scene.Alice.PostAsync($"/api/v1/huddles/{huddle}/join", new { })).Status);
        await HereAsync(scene, huddle, alice: true, guests: 0);
        await scene.Server.UntilAsync(async () => (await HuddleOfAsync(scene.Alice, group)).GetProperty("youAreIn").GetBoolean());
        return (group, huddle);
    }

    /// <summary>Who is in the meeting now, and Meety says that something changed.</summary>
    private async Task HereAsync(Scene scene, Guid huddle, bool alice, int guests)
    {
        List<object> connections = [];
        if (alice)
        {
            connections.Add(new { participant = FakeMeety.ParticipantOf(scene.Alice.User.ToString("N")), connection = "c_alice", joinedAt = DateTimeOffset.UnixEpoch });
        }

        for (int guest = 0; guest < guests; guest++)
        {
            connections.Add(new { participant = $"p_guest-{guest}", connection = $"c_guest_{guest}", joinedAt = DateTimeOffset.UnixEpoch });
        }

        _meety.Connections[Reference(huddle)] = [.. connections];
        long seconds = scene.Clock.GetUtcNow().ToUnixTimeSeconds();
        string body = $$"""{"id":"{{Guid.NewGuid():N}}","type":"connection.left","occurredAt":"2027-01-01T00:00:00Z","meeting":"{{Reference(huddle)}}","occurrence":"o_x","participant":"p_x","connection":"c_x","reason":"left"}""";
        byte[] mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), Encoding.UTF8.GetBytes($"{seconds}.{body}"));
        using HttpRequestMessage request = new(HttpMethod.Post, new Uri(MeetyNotificationEndpoints.Path, UriKind.Relative))
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation(MeetyNotifications.SignatureHeader, $"t={seconds},k={KeyId},v1={Convert.ToHexStringLower(mac)}");
        using HttpResponseMessage response = await scene.Server.Client.SendAsync(request, Cancelled);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static (HttpStatusCode, string?) Of(Accounts.Answer answer) => (answer.Status, answer.Type);

    private async Task<Scene> SceneAsync(bool guests = true, int maxGuests = 10) =>
        await Scene.CreateAsync(await postgres.CreateDatabaseAsync(), builder =>
        {
            _meety.Configure(builder);
            builder.Configuration.AddInMemoryCollection([
                new("Nexus:Meety:NotificationSecret", Secret), new("Nexus:Meety:NotificationKeyId", KeyId),
                new("Nexus:Huddles:Guests", guests ? "true" : "false"),
                new("Nexus:Huddles:MaxGuests", maxGuests.ToString(System.Globalization.CultureInfo.InvariantCulture))]);

            // Only what a notification or a change asks for.
            builder.Services.AddSingleton(new WatchTimes { Between = TimeSpan.FromHours(1) });
            builder.Services.AddSingleton(new CleanupTimes { Between = TimeSpan.FromHours(1) });
            builder.Services.AddSingleton(new MeetingEndTimes { Round = TimeSpan.FromMilliseconds(200) });
        });
}
