using System.Net;
using System.Text.Json;
using Meety.Nexus.Server.Hosting;

namespace Meety.Nexus.IntegrationTests;

/// <summary>Channels: unique names, finding and joining, private ones hidden, archive, lasting without members, default
/// channels, and who may create them.</summary>
public sealed class ChannelTests(PostgresServer postgres)
{
    [Fact]
    public async Task PublicChannel_IsFoundAndJoined_WithItsWholeHistory()
    {
        await using Scene scene = await SceneAsync();
        Accounts.Answer created = await CreateAsync(scene.Alice, "#General", topic: "  Everything else  ");
        Assert.Equal(HttpStatusCode.Created, created.Status);
        JsonElement channel = created.Body.GetProperty("channel");
        Assert.Equal(("channel", "General", "public", "Everything else", "all", "owner"), (created.Body.GetProperty("kind").GetString(),
            created.Body.GetProperty("name").GetString(), channel.GetProperty("visibility").GetString(), channel.GetProperty("topic").GetString(),
            created.Body.GetProperty("history").GetString(), created.Body.GetProperty("role").GetString()));
        Guid id = created.Body.GetProperty("id").GetGuid();
        await SendAsync(scene.Alice, id, "Before Bob");

        Assert.Equal((HttpStatusCode.Conflict, Problems.ChannelNameTaken), Of(await CreateAsync(scene.Bob, "general")));
        Assert.Equal((HttpStatusCode.BadRequest, Problems.InvalidName), Of(await CreateAsync(scene.Bob, "  #  ")));

        JsonElement found = Assert.Single(await FindAsync(scene.Bob, "ENER"));
        Assert.Equal((id, "General", 1, false), (found.GetProperty("id").GetGuid(), found.GetProperty("name").GetString(),
            found.GetProperty("members").GetInt32(), found.GetProperty("joined").GetBoolean()));
        Assert.Empty(await FindAsync(scene.Bob, "nothing like it"));

        Assert.Equal(HttpStatusCode.NotFound, (await scene.Bob.GetAsync($"/api/v1/conversations/{id}")).Status); // Not a member yet.
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Bob.PostAsync($"/api/v1/channels/{id}/membership", new { })).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Bob.PostAsync($"/api/v1/channels/{id}/membership", new { })).Status); // Again: nothing changes.
        Assert.Equal(["Before Bob"], await TextsAsync(scene.Bob, id));
        JsonElement listed = Assert.Single(await ListAsync(scene.Bob));
        Assert.Equal(("channel", "General", 2), (listed.GetProperty("kind").GetString(), listed.GetProperty("name").GetString(),
            listed.GetProperty("members").GetInt32()));
        Assert.True(Assert.Single(await FindAsync(scene.Bob, null)).GetProperty("joined").GetBoolean());

        // Only owners change it; the name stays unique, and a channel keeps one.
        Assert.Equal(Problems.OwnersOnly, (await scene.Bob.PatchAsync($"/api/v1/conversations/{id}", new { topic = "Mine" })).Type);
        Guid other = (await CreateAsync(scene.Alice, "Random")).Body.GetProperty("id").GetGuid();
        Assert.Equal(Problems.ChannelNameTaken, (await scene.Alice.PatchAsync($"/api/v1/conversations/{other}", new { name = "GENERAL" })).Type);
        Assert.Equal(Problems.InvalidConversation, (await scene.Alice.PatchAsync($"/api/v1/conversations/{other}", new { name = "" })).Type);
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Alice.PatchAsync($"/api/v1/conversations/{id}", new { name = "#Lobby", topic = "" })).Status);
        JsonElement changed = (await scene.Bob.GetAsync($"/api/v1/conversations/{id}")).Body;
        Assert.Equal(("Lobby", JsonValueKind.Null), (changed.GetProperty("name").GetString(), changed.GetProperty("channel").GetProperty("topic").ValueKind));
        Assert.Equal(HttpStatusCode.Created, (await CreateAsync(scene.Bob, "General")).Status); // Free again.
    }

    [Fact]
    public async Task PrivateChannel_ExistsOnlyForItsMembers()
    {
        await using Scene scene = await SceneAsync();
        Accounts.Answer created = await CreateAsync(scene.Alice, "Board", visibility: "private");
        Assert.Equal("joined", created.Body.GetProperty("history").GetString());
        Guid id = created.Body.GetProperty("id").GetGuid();
        await SendAsync(scene.Alice, id, "Before Bob");

        Assert.Empty(await FindAsync(scene.Carol, "board"));
        Assert.Equal((HttpStatusCode.NotFound, Problems.ConversationNotFound), Of(await scene.Carol.PostAsync($"/api/v1/channels/{id}/membership", new { })));
        Assert.Equal((HttpStatusCode.Conflict, Problems.ChannelNameTaken), Of(await CreateAsync(scene.Carol, "board"))); // Names are unique for all.

        Assert.Equal(HttpStatusCode.NoContent, (await scene.Alice.PostAsync($"/api/v1/conversations/{id}/members", new { users = new[] { scene.Bob.User } })).Status);
        Assert.Empty(await TextsAsync(scene.Bob, id));
        Assert.Equal("private", Assert.Single(await FindAsync(scene.Bob, "board")).GetProperty("channel").GetProperty("visibility").GetString());
    }

    [Fact]
    public async Task ArchivedChannel_IsReadNotWritten_UntilRestored()
    {
        await using Scene scene = await SceneAsync();
        Guid id = (await CreateAsync(scene.Alice, "Project")).Body.GetProperty("id").GetGuid();
        await scene.Bob.PostAsync($"/api/v1/channels/{id}/membership", new { });
        Guid message = (await SendAsync(scene.Bob, id, "Done")).Body.GetProperty("id").GetGuid();

        Assert.Equal(Problems.OwnersOnly, (await scene.Bob.PutAsync($"/api/v1/channels/{id}/archived", new { archived = true })).Type);
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Alice.PutAsync($"/api/v1/channels/{id}/archived", new { archived = true })).Status);
        string at = $"/api/v1/conversations/{id}";
        Accounts.Answer[] refused =
        [
            await scene.Bob.PostAsync($"{at}/messages", new { requestId = Guid.NewGuid(), text = "More" }),
            await scene.Bob.PatchAsync($"{at}/messages/{message}", new { text = "Changed", expectedContentRevision = 1 }),
            await scene.Bob.DeleteAsync($"{at}/messages/{message}"),
            await scene.Alice.PutAsync($"{at}/messages/{message}/reactions", new { emoji = "👍", on = true }),
        ];
        Assert.All(refused, answer => Assert.Equal((HttpStatusCode.Conflict, Problems.ChannelArchived), Of(answer)));
        Assert.NotEqual(JsonValueKind.Null, (await scene.Bob.GetAsync(at)).Body.GetProperty("channel").GetProperty("archivedAt").ValueKind);

        // Still found and joined, to read it.
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Carol.PostAsync($"/api/v1/channels/{id}/membership", new { })).Status);
        Assert.Equal(["Done"], await TextsAsync(scene.Carol, id));

        Assert.Equal(HttpStatusCode.NoContent, (await scene.Alice.PutAsync($"/api/v1/channels/{id}/archived", new { archived = false })).Status);
        await SendAsync(scene.Carol, id, "Back");
        Guid group = (await scene.Alice.PostAsync("/api/v1/conversations", new { kind = "group", name = "Team", members = new[] { scene.Bob.User } }))
            .Body.GetProperty("id").GetGuid();
        Assert.Equal(Problems.NotAChannel, (await scene.Alice.PutAsync($"/api/v1/channels/{group}/archived", new { archived = true })).Type);
        Assert.Equal(Problems.NotAChannel, (await scene.Alice.PatchAsync($"/api/v1/conversations/{group}", new { topic = "No" })).Type);
    }

    [Fact]
    public async Task Channel_StaysWhenItsLastMemberLeaves()
    {
        await using Scene scene = await SceneAsync();
        Guid id = (await CreateAsync(scene.Alice, "Quiet")).Body.GetProperty("id").GetGuid();
        await SendAsync(scene.Alice, id, "Anybody?");
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Alice.DeleteAsync($"/api/v1/conversations/{id}/members/{scene.Alice.User}")).Status);

        Assert.Equal(0, Assert.Single(await FindAsync(scene.Bob, "quiet")).GetProperty("members").GetInt32());
        await scene.Bob.PostAsync($"/api/v1/channels/{id}/membership", new { });
        Assert.Equal(["Anybody?"], await TextsAsync(scene.Bob, id));
        Assert.Equal("member", (await scene.Bob.GetAsync($"/api/v1/conversations/{id}")).Body.GetProperty("role").GetString());
    }

    [Fact]
    public async Task NewUsers_JoinTheDefaultChannels()
    {
        await using Scene scene = await SceneAsync();
        Guid welcome = (await CreateAsync(scene.Alice, "Welcome")).Body.GetProperty("id").GetGuid();
        Guid archived = (await CreateAsync(scene.Alice, "Old")).Body.GetProperty("id").GetGuid();
        await CreateAsync(scene.Alice, "Other");
        Assert.Equal(2, await PostgresServer.ExecuteAsync(scene.Connection,
            $"UPDATE conversations SET joins_new_users = true WHERE id IN ('{welcome}', '{archived}')"));
        await scene.Alice.PutAsync($"/api/v1/channels/{archived}/archived", new { archived = true });

        Device dave = await scene.SignInAsync("dave");
        Assert.Equal([welcome], (await ListAsync(dave)).Select(item => item.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task WhereAdministratorsCreateThem_UsersCannot()
    {
        await using Scene scene = await Scene.CreateAsync(await postgres.CreateDatabaseAsync(), arguments: ["--Nexus:Messages:Channels:Creators=Administrators"]);
        Assert.Equal((HttpStatusCode.Forbidden, Problems.ChannelsByAdministrators), Of(await CreateAsync(scene.Alice, "Mine")));
        Assert.Empty(await FindAsync(scene.Alice, null));
        Assert.False(await CreatesChannelsAsync(scene.Alice));
    }

    [Fact]
    public async Task ByDefault_TheAccountSaysUsersCreateThem()
    {
        await using Scene scene = await Scene.CreateAsync(await postgres.CreateDatabaseAsync());
        Assert.True(await CreatesChannelsAsync(scene.Alice));
    }

    private static async Task<bool> CreatesChannelsAsync(Device device) =>
        (await device.GetAsync("/api/v1/account")).Body.GetProperty("features").GetProperty("createsChannels").GetBoolean();

    private static (HttpStatusCode, string?) Of(Accounts.Answer answer) => (answer.Status, answer.Type);

    private static Task<Accounts.Answer> CreateAsync(Device device, string name, string? visibility = null, string? topic = null) =>
        device.PostAsync("/api/v1/channels", new { name, visibility, topic });

    private static async Task<JsonElement[]> FindAsync(Device device, string? query)
    {
        Accounts.Answer answer = await device.GetAsync(query is null ? "/api/v1/channels" : $"/api/v1/channels?query={Uri.EscapeDataString(query)}");
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        return [.. answer.Body.GetProperty("channels").EnumerateArray()];
    }

    private static async Task<Accounts.Answer> SendAsync(Device device, Guid id, string text)
    {
        Accounts.Answer sent = await device.PostAsync($"/api/v1/conversations/{id}/messages", new { requestId = Guid.NewGuid(), text });
        Assert.Equal(HttpStatusCode.Created, sent.Status);
        return sent;
    }

    private static async Task<JsonElement[]> ListAsync(Device device) =>
        [.. (await device.GetAsync("/api/v1/conversations")).Body.GetProperty("conversations").EnumerateArray()];

    private static async Task<string?[]> TextsAsync(Device device, Guid id) =>
        [.. (await device.GetAsync($"/api/v1/conversations/{id}/messages")).Body.GetProperty("messages").EnumerateArray()
            .Select(message => message.GetProperty("text").GetString())];

    private async Task<Scene> SceneAsync() => await Scene.CreateAsync(await postgres.CreateDatabaseAsync());
}
