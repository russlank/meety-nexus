using System.Net;
using System.Text.Json;
using Meety.Nexus.Server.Hosting;

namespace Meety.Nexus.IntegrationTests;

/// <summary>Administrators run channels without reading them: create for an owner, change, archive, make owner, delete,
/// each audited and told to the members.</summary>
public sealed class ChannelAdministrationTests(PostgresServer postgres)
{
    [Fact]
    public async Task Administrators_CreateAndRunChannels_WithoutSeeingMessages()
    {
        await using Scene scene = await SceneAsync();
        AdminPage page = await AdminPage.SignInAsync(scene.Server);

        AdminPage.Answer created = await page.SendAsync(HttpMethod.Post, "channels",
            new { name = "#Announcements", owner = scene.Alice.User, visibility = "private", topic = "News", joinsNewUsers = true });
        Assert.Equal(HttpStatusCode.Created, created.Status);
        Guid id = created.Body.GetProperty("id").GetGuid();
        Assert.Equal(("Announcements", "private", 1, 1, true), (created.Body.GetProperty("name").GetString(), created.Body.GetProperty("visibility").GetString(),
            created.Body.GetProperty("members").GetInt32(), created.Body.GetProperty("owners").GetInt32(), created.Body.GetProperty("joinsNewUsers").GetBoolean()));
        Assert.Equal("owner", (await scene.Alice.GetAsync($"/api/v1/conversations/{id}")).Body.GetProperty("role").GetString());
        await scene.Alice.PostAsync($"/api/v1/conversations/{id}/messages", new { requestId = Guid.NewGuid(), text = "Only for members" });

        Assert.Equal((HttpStatusCode.Conflict, Problems.ChannelNameTaken), Short(await page.SendAsync(HttpMethod.Post, "channels", new { name = "announcements", owner = scene.Bob.User })));
        Assert.Equal((HttpStatusCode.NotFound, Problems.UserNotFound), Short(await page.SendAsync(HttpMethod.Post, "channels", new { name = "Other", owner = Guid.NewGuid() })));
        Assert.Equal(HttpStatusCode.BadRequest, (await page.SendAsync(HttpMethod.Post, "channels", new { name = "#", owner = scene.Bob.User })).Status);

        // Private channels are listed too, by name; nothing of what is written.
        await scene.Bob.PostAsync("/api/v1/channels", new { name = "Random" });
        JsonElement list = (await page.GetAsync("channels")).Body;
        Assert.Equal(["Announcements", "Random"], list.GetProperty("channels").EnumerateArray().Select(channel => channel.GetProperty("name").GetString()));
        Assert.DoesNotContain("Only for members", list.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(["Random"], (await page.GetAsync("channels?search=RAND")).Body.GetProperty("channels").EnumerateArray()
            .Select(channel => channel.GetProperty("name").GetString()));

        // A new user joins it; administrators change, archive and restore it.
        Device dave = await scene.SignInAsync("dave");
        Assert.Contains(id, (await dave.GetAsync("/api/v1/conversations")).Body.GetProperty("conversations").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()));
        AdminPage.Answer changed = await page.SendAsync(HttpMethod.Patch, $"channels/{id}", new { name = "News", topic = "", joinsNewUsers = false, archived = true });
        Assert.Equal((HttpStatusCode.OK, "News", JsonValueKind.Null, false), (changed.Status, changed.Body.GetProperty("name").GetString(),
            changed.Body.GetProperty("topic").ValueKind, changed.Body.GetProperty("joinsNewUsers").GetBoolean()));
        Assert.NotEqual(JsonValueKind.Null, changed.Body.GetProperty("archivedAt").ValueKind);
        Assert.Equal(Problems.ChannelArchived, (await scene.Alice.PostAsync($"/api/v1/conversations/{id}/messages", new { requestId = Guid.NewGuid(), text = "Late" })).Type);
        Assert.Equal((HttpStatusCode.Conflict, Problems.ChannelNameTaken), Short(await page.SendAsync(HttpMethod.Patch, $"channels/{id}", new { name = "random" })));
        Assert.Equal(JsonValueKind.Null, (await page.SendAsync(HttpMethod.Patch, $"channels/{id}", new { archived = false })).Body.GetProperty("archivedAt").ValueKind);

        // The owner leaves (Dave, there longest, becomes owner); an administrator makes Carol owner, joining her.
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Alice.DeleteAsync($"/api/v1/conversations/{id}/members/{scene.Alice.User}")).Status);
        AdminPage.Answer owned = await page.SendAsync(HttpMethod.Put, $"channels/{id}/owners/{scene.Carol.User}");
        Assert.Equal((HttpStatusCode.OK, 2, 2), (owned.Status, owned.Body.GetProperty("members").GetInt32(), owned.Body.GetProperty("owners").GetInt32()));
        Assert.Equal("owner", (await scene.Carol.GetAsync($"/api/v1/conversations/{id}")).Body.GetProperty("role").GetString());
        Assert.Equal(HttpStatusCode.OK, (await page.SendAsync(HttpMethod.Put, $"channels/{id}/owners/{scene.Carol.User}")).Status); // Again: nothing changes.

        // Only channels: a group is no channel for administrators.
        Guid group = (await scene.Bob.PostAsync("/api/v1/conversations", new { kind = "group", name = "Team", members = new[] { scene.Carol.User } })).Body.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await page.GetAsync($"channels/{group}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await page.SendAsync(HttpMethod.Delete, $"channels/{group}")).Status);

        Assert.Equal(HttpStatusCode.NoContent, (await page.SendAsync(HttpMethod.Delete, $"channels/{id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await scene.Carol.GetAsync($"/api/v1/conversations/{id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await page.GetAsync($"channels/{id}")).Status);

        Assert.Equal("createchannel,changechannel,archivechannel,restorechannel,makechannelowner,deletechannel", await PostgresServer.ReadAsync<string>(scene.Connection,
            "SELECT string_agg(action, ',' ORDER BY id) FROM audit_records WHERE action LIKE '%channel%'"));
    }

    private static (HttpStatusCode, string?) Short(AdminPage.Answer answer) => (answer.Status, answer.Type);

    private async Task<Scene> SceneAsync() => await Scene.CreateAsync(await postgres.CreateDatabaseAsync());
}
