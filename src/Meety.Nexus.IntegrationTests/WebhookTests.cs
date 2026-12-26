using System.Net;
using System.Text.Json;
using Meety.Nexus.Server.Hosting;

namespace Meety.Nexus.IntegrationTests;

/// <summary>Incoming webhooks: owners make them, programs post through their address, members see the messages as from an
/// app; removed webhooks leave their messages; settings, limits and administrators.</summary>
public sealed class WebhookTests(PostgresServer postgres)
{
    [Fact]
    public async Task Program_PostsThroughTheAddress_AndMembersSeeAnApp()
    {
        await using Scene scene = await SceneAsync();
        Guid id = await ChannelAsync(scene, "Builds", "private");
        Assert.Equal((HttpStatusCode.Conflict, Problems.OwnersOnly), Of(await CreateAsync(scene.Bob, id, "Mine")));
        Assert.Equal((HttpStatusCode.BadRequest, Problems.InvalidName), Of(await CreateAsync(scene.Alice, id, "  ")));

        Accounts.Answer created = await CreateAsync(scene.Alice, id, " Build server ");
        Assert.Equal(HttpStatusCode.Created, created.Status);
        string url = created.Body.GetProperty("url").GetString()!;
        Assert.Matches("^https?://[^/]+/hooks/[A-Za-z0-9_-]{64}$", url);
        JsonElement webhook = created.Body.GetProperty("webhook");
        Assert.Equal(("Build server", scene.Alice.User), (webhook.GetProperty("name").GetString(), webhook.GetProperty("createdBy").GetProperty("id").GetGuid()));

        // Members see it, never its address.
        Accounts.Answer listed = await scene.Bob.GetAsync($"/api/v1/conversations/{id}/webhooks");
        Assert.Equal(("Build server", true), (Assert.Single(listed.Body.GetProperty("webhooks").EnumerateArray()).GetProperty("name").GetString(),
            listed.Body.GetProperty("ownersCreate").GetBoolean()));
        Assert.DoesNotContain(Token(url), listed.Body.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await scene.Carol.GetAsync($"/api/v1/conversations/{id}/webhooks")).Status);

        // A program posts, also in a thread, and repeats a request safely.
        Guid request = Guid.NewGuid();
        Accounts.Answer posted = await PostAsync(scene, url, new { text = "Build **812** failed @bob", requestId = request });
        Assert.Equal(HttpStatusCode.OK, posted.Status);
        Guid message = posted.Body.GetProperty("id").GetGuid();
        Assert.Equal(message, (await PostAsync(scene, url, new { text = "Build **812** failed @bob", requestId = request })).Body.GetProperty("id").GetGuid());
        Assert.Equal((HttpStatusCode.Conflict, Problems.RequestIdReused), Of(await PostAsync(scene, url, new { text = "Other", requestId = request })));
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(scene, url, new { text = "Log attached", threadId = message })).Status);
        Assert.Equal((HttpStatusCode.NotFound, Problems.MessageNotFound), Of(await PostAsync(scene, url, new { text = "x", threadId = Guid.NewGuid() })));
        Assert.Equal((HttpStatusCode.BadRequest, Problems.InvalidMessage), Of(await PostAsync(scene, url, new { text = "  " })));

        JsonElement seen = Assert.Single((await scene.Bob.GetAsync($"/api/v1/conversations/{id}/messages")).Body.GetProperty("messages").EnumerateArray());
        Assert.Equal((JsonValueKind.Null, "Build server", false, 1), (seen.GetProperty("author").ValueKind, seen.GetProperty("app").GetProperty("name").GetString(),
            seen.GetProperty("app").GetProperty("removed").GetBoolean(), seen.GetProperty("replies").GetInt32()));
        JsonElement bobs = Assert.Single((await scene.Bob.GetAsync("/api/v1/conversations")).Body.GetProperty("conversations").EnumerateArray());
        Assert.Equal(1, bobs.GetProperty("unread").GetInt32());
        Assert.Equal(JsonValueKind.Null, (await scene.Bob.GetAsync($"/api/v1/conversations/{id}/messages")).Body.GetProperty("messages")[0]
            .GetProperty("editedAt").ValueKind);
        Assert.Equal(1L, await PostgresServer.ReadAsync<long>(scene.Connection,
            $"SELECT count(*) FROM message_mentions WHERE message_id = '{message}' AND user_id = '{scene.Bob.User}'"));

        // Members reply and react; nobody edits it; only owners delete it.
        Assert.Equal(HttpStatusCode.OK, (await scene.Bob.PutAsync($"/api/v1/conversations/{id}/messages/{message}/reactions", new { emoji = "👀", on = true })).Status);
        Assert.Equal(Problems.NotTheAuthor, (await scene.Alice.PatchAsync($"/api/v1/conversations/{id}/messages/{message}", new { text = "x", expectedContentRevision = 1 })).Type);
        Assert.Equal(Problems.NotTheAuthor, (await scene.Bob.DeleteAsync($"/api/v1/conversations/{id}/messages/{message}")).Type);
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Alice.DeleteAsync($"/api/v1/conversations/{id}/messages/{message}")).Status);
    }

    [Fact]
    public async Task Program_PostsWithTheTokenInAHeader_AndWithoutOneIsRefusedLikeAnUnknownOne()
    {
        await using Scene scene = await SceneAsync();
        Guid id = await ChannelAsync(scene, "Builds");
        Accounts.Answer created = await CreateAsync(scene.Alice, id, "CI");
        string url = created.Body.GetProperty("url").GetString()!;
        string token = created.Body.GetProperty("token").GetString()!;
        Assert.Equal(Token(url), token);

        Assert.Equal(HttpStatusCode.OK, (await scene.Server.SendAsync(HttpMethod.Post, "/hooks", new { text = "Build 813 passed" }, token)).Status);
        Assert.Equal((HttpStatusCode.NotFound, Problems.WebhookNotFound),
            Of(await scene.Server.SendAsync(HttpMethod.Post, "/hooks", new { text = "x" })));
        Assert.Equal((HttpStatusCode.NotFound, Problems.WebhookNotFound),
            Of(await scene.Server.SendAsync(HttpMethod.Post, "/hooks", new { text = "x" }, scene.Alice.Token))); // A device token.
        JsonElement message = Assert.Single((await scene.Bob.GetAsync($"/api/v1/conversations/{id}/messages")).Body.GetProperty("messages").EnumerateArray());
        Assert.Equal("CI", message.GetProperty("app").GetProperty("name").GetString());
    }

    [Fact]
    public async Task RemovedWebhook_StopsAtOnce_AndItsMessagesKeepTheName()
    {
        await using Scene scene = await SceneAsync();
        Guid id = await ChannelAsync(scene, "Alerts");
        Accounts.Answer created = await CreateAsync(scene.Alice, id, "Monitor");
        string url = created.Body.GetProperty("url").GetString()!;
        Guid webhook = created.Body.GetProperty("webhook").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(scene, url, new { text = "Disk 91 %" })).Status);

        // A mistyped address is refused like an unknown one.
        string token = Token(url);
        string mistyped = url[..^1] + (token[^1] == 'A' ? 'B' : 'A');
        Assert.Equal((HttpStatusCode.NotFound, Problems.WebhookNotFound), Of(await PostAsync(scene, mistyped, new { text = "x" })));
        Assert.Equal((HttpStatusCode.NotFound, Problems.WebhookNotFound), Of(await PostAsync(scene, url[..^64] + "short", new { text = "x" })));

        Assert.Equal(HttpStatusCode.NoContent, (await scene.Alice.DeleteAsync($"/api/v1/conversations/{id}/webhooks/{webhook}")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await scene.Alice.DeleteAsync($"/api/v1/conversations/{id}/webhooks/{webhook}")).Status); // Again.
        Assert.Equal((HttpStatusCode.NotFound, Problems.WebhookNotFound), Of(await PostAsync(scene, url, new { text = "After" })));
        Assert.Empty((await scene.Alice.GetAsync($"/api/v1/conversations/{id}/webhooks")).Body.GetProperty("webhooks").EnumerateArray());
        JsonElement app = Assert.Single((await scene.Alice.GetAsync($"/api/v1/conversations/{id}/messages")).Body.GetProperty("messages").EnumerateArray())
            .GetProperty("app");
        Assert.Equal(("Monitor", true), (app.GetProperty("name").GetString(), app.GetProperty("removed").GetBoolean()));
        Assert.Equal("createwebhook,removewebhook", await PostgresServer.ReadAsync<string>(scene.Connection,
            "SELECT string_agg(action, ',' ORDER BY id) FROM audit_records WHERE action LIKE '%webhook%'"));
    }

    [Fact]
    public async Task ArchivedChannel_RefusesPosts_AndAChannelHasTenAtMost()
    {
        await using Scene scene = await SceneAsync();
        Guid id = await ChannelAsync(scene, "Ops");
        string url = (await CreateAsync(scene.Alice, id, "Hook 1")).Body.GetProperty("url").GetString()!;
        for (int number = 2; number <= 10; number++)
        {
            Assert.Equal(HttpStatusCode.Created, (await CreateAsync(scene.Alice, id, $"Hook {number}")).Status);
        }

        Assert.Equal((HttpStatusCode.Conflict, Problems.TooManyWebhooks), Of(await CreateAsync(scene.Alice, id, "Hook 11")));
        await scene.Alice.PutAsync($"/api/v1/channels/{id}/archived", new { archived = true });
        Assert.Equal((HttpStatusCode.Conflict, Problems.ChannelArchived), Of(await PostAsync(scene, url, new { text = "x" })));
        await scene.Alice.PutAsync($"/api/v1/channels/{id}/archived", new { archived = false });
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(scene, url, new { text = "Back" })).Status);

        Guid group = (await scene.Alice.PostAsync("/api/v1/conversations", new { kind = "group", name = "Team", members = new[] { scene.Bob.User } }))
            .Body.GetProperty("id").GetGuid();
        Assert.Equal((HttpStatusCode.Conflict, Problems.NotAChannel), Of(await CreateAsync(scene.Alice, group, "No")));
    }

    [Fact]
    public async Task Webhook_PostsAtItsRate_ThenWaits()
    {
        await using Scene scene = await Scene.CreateAsync(await postgres.CreateDatabaseAsync(),
            arguments: ["--Nexus:Messages:Channels:WebhookMessagesPerMinute=2"]);
        Guid id = await ChannelAsync(scene, "Noisy");
        string url = (await CreateAsync(scene.Alice, id, "Chatty")).Body.GetProperty("url").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(scene, url, new { text = "1" })).Status);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(scene, url, new { text = "2" })).Status);
        Accounts.Answer third = await PostAsync(scene, url, new { text = "3" });
        Assert.Equal(HttpStatusCode.TooManyRequests, third.Status);
        Assert.True(third.Headers.Contains("Retry-After"));
    }

    [Fact]
    public async Task WhereAdministratorsMakeThem_OwnersCannot_AndAdministratorsSeeAll()
    {
        await using Scene scene = await Scene.CreateAsync(await postgres.CreateDatabaseAsync(),
            arguments: ["--Nexus:Messages:Channels:Webhooks=Administrators"]);
        Guid id = await ChannelAsync(scene, "Releases");
        Assert.Equal((HttpStatusCode.Forbidden, Problems.WebhooksByAdministrators), Of(await CreateAsync(scene.Alice, id, "Mine")));
        Assert.False((await scene.Alice.GetAsync($"/api/v1/conversations/{id}/webhooks")).Body.GetProperty("ownersCreate").GetBoolean());

        AdminPage page = await AdminPage.SignInAsync(scene.Server);
        AdminPage.Answer made = await page.SendAsync(HttpMethod.Post, $"channels/{id}/webhooks", new { name = "CI" });
        Assert.Equal(HttpStatusCode.Created, made.Status);
        string url = made.Body.GetProperty("url").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(scene, url, new { text = "Released 0.6.0" })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await page.SendAsync(HttpMethod.Post, $"channels/{Guid.NewGuid()}/webhooks", new { name = "CI" })).Status);

        JsonElement listed = Assert.Single((await page.GetAsync("webhooks")).Body.GetProperty("webhooks").EnumerateArray());
        Assert.Equal(("CI", "Releases", JsonValueKind.Null, false), (listed.GetProperty("name").GetString(), listed.GetProperty("channelName").GetString(),
            listed.GetProperty("createdBy").ValueKind, listed.GetProperty("olderKey").GetBoolean()));
        Assert.NotEqual(JsonValueKind.Null, listed.GetProperty("lastUsedAt").ValueKind);
        Assert.DoesNotContain("Released", (await page.GetAsync("webhooks")).Body.GetRawText(), StringComparison.Ordinal);

        Guid webhook = listed.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await page.SendAsync(HttpMethod.Delete, $"webhooks/{webhook}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(scene, url, new { text = "x" })).Status);
        Assert.Empty((await page.GetAsync("webhooks")).Body.GetProperty("webhooks").EnumerateArray());
    }

    [Fact]
    public async Task SwitchedOff_ExistingWebhooksAcceptNothing()
    {
        await using Scene scene = await Scene.CreateAsync(await postgres.CreateDatabaseAsync(), arguments: ["--Nexus:Messages:Channels:Webhooks=Off"]);
        Guid id = await ChannelAsync(scene, "Quiet");
        Assert.Equal((HttpStatusCode.Forbidden, Problems.WebhooksOff), Of(await CreateAsync(scene.Alice, id, "Mine")));
        AdminPage page = await AdminPage.SignInAsync(scene.Server);
        Assert.Equal(HttpStatusCode.Forbidden, (await page.SendAsync(HttpMethod.Post, $"channels/{id}/webhooks", new { name = "CI" })).Status);
    }

    private static string Token(string url) => url[(url.LastIndexOf('/') + 1)..];

    private static Task<Accounts.Answer> PostAsync(Scene scene, string url, object body) =>
        scene.Server.SendAsync(HttpMethod.Post, new Uri(url).AbsolutePath, body);

    private static Task<Accounts.Answer> CreateAsync(Device device, Guid id, string name) =>
        device.PostAsync($"/api/v1/conversations/{id}/webhooks", new { name });

    /// <summary>Alice owns it, Bob is a member.</summary>
    private static async Task<Guid> ChannelAsync(Scene scene, string name, string visibility = "public")
    {
        Guid id = (await scene.Alice.PostAsync("/api/v1/channels", new { name, visibility })).Body.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent,
            (await scene.Alice.PostAsync($"/api/v1/conversations/{id}/members", new { users = new[] { scene.Bob.User } })).Status);
        return id;
    }

    private static (HttpStatusCode, string?) Of(Accounts.Answer answer) => (answer.Status, answer.Type);

    private async Task<Scene> SceneAsync() => await Scene.CreateAsync(await postgres.CreateDatabaseAsync());
}
