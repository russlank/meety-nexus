using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Meety.Nexus.IntegrationTests;

/// <summary>Tokens with the server's signature: forged ones are refused, and those from before signing are replaced
/// as devices connect, without signing anybody out.</summary>
public sealed class SignedSecretTests(PostgresServer postgres)
{
    private const string Header = "Nexus-Token";

    [Fact]
    public async Task UntaggedToken_IsReplaced_AndBothWorkMeanwhile()
    {
        await using Scene scene = await Scene.CreateAsync(await postgres.CreateDatabaseAsync());
        Assert.Equal(64, scene.Alice.Token.Length);
        Assert.False((await scene.Alice.GetAsync("/api/v1/me")).Headers.Contains(Header));

        // A token as devices had them before signing.
        string untagged = RunningServer.RandomPart();
        await ForgetSignatureAsync(scene, scene.Alice.User, untagged);
        Assert.Equal(1L, await DevicesOnOlderKeysAsync(scene));

        Accounts.Answer first = await scene.Server.SendAsync(HttpMethod.Get, "/api/v1/me", token: untagged);
        Assert.Equal(HttpStatusCode.OK, first.Status);
        string replacement = Assert.Single(first.Headers.GetValues(Header));
        Assert.Equal(64, replacement.Length);
        Assert.Equal(0L, await DevicesOnOlderKeysAsync(scene));

        // A request that was on its way with the old token still works, and learns the same replacement.
        Accounts.Answer late = await scene.Server.SendAsync(HttpMethod.Get, "/api/v1/me", token: untagged);
        Assert.Equal((HttpStatusCode.OK, replacement), (late.Status, Assert.Single(late.Headers.GetValues(Header))));
        Accounts.Answer renewed = await scene.Server.SendAsync(HttpMethod.Get, "/api/v1/me", token: replacement);
        Assert.Equal(HttpStatusCode.OK, renewed.Status);
        Assert.False(renewed.Headers.Contains(Header));
    }

    [Fact]
    public async Task Browser_GetsTheReplacementAsItsCookie()
    {
        await using Scene scene = await Scene.CreateAsync(await postgres.CreateDatabaseAsync());
        string untagged = RunningServer.RandomPart();
        await ForgetSignatureAsync(scene, scene.Bob.User, untagged);
        Accounts.Answer me = await scene.Server.SendAsync(HttpMethod.Get, "/api/v1/me", cookie: $"__Host-nexus-device={untagged}");
        Assert.Equal(HttpStatusCode.OK, me.Status);
        Assert.False(me.Headers.Contains(Header)); // The page never sees a token.
        string cookie = Assert.Single(me.Headers.GetValues("Set-Cookie")).Split("; ")[0];
        Assert.NotEqual($"__Host-nexus-device={untagged}", cookie);
        Assert.Equal(HttpStatusCode.OK, (await scene.Server.SendAsync(HttpMethod.Get, "/api/v1/me", cookie: cookie)).Status);
    }

    [Fact]
    public async Task ForgedTokens_AndCodes_AreRefused_AsUnknownOnes()
    {
        await using Scene scene = await Scene.CreateAsync(await postgres.CreateDatabaseAsync());
        string token = scene.Alice.Token;
        char last = token[^1] == 'A' ? 'B' : 'A';
        Accounts.Answer forged = await scene.Server.SendAsync(HttpMethod.Get, "/api/v1/me", token: token[..^1] + last);
        Accounts.Answer unknown = await scene.Server.SendAsync(HttpMethod.Get, "/api/v1/me", token: "wrong");
        Assert.Equal((unknown.Status, unknown.Type), (forged.Status, forged.Type));

        string code = await scene.Server.CreateCodeAsync("carol");
        string wrongTag = code[..^1] + (code[^1] == 'Z' ? 'Y' : 'Z');
        Assert.Equal(HttpStatusCode.BadRequest, (await scene.Server.EnrolAsync(wrongTag)).Status);
        Assert.Equal(HttpStatusCode.Created, (await scene.Server.EnrolAsync(code)).Status);
    }

    /// <summary>The device of the user keeps an unsigned token, as before signing.</summary>
    private static async Task ForgetSignatureAsync(Scene scene, Guid user, string token)
    {
        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        Assert.Equal(1, await PostgresServer.ExecuteAsync(scene.Connection,
            $"UPDATE devices SET token_hash = '\\x{hash}', token_key = NULL WHERE user_id = '{user}'"));
    }

    private static Task<long> DevicesOnOlderKeysAsync(Scene scene) =>
        PostgresServer.ReadAsync<long>(scene.Connection, "SELECT count(*) FROM devices WHERE token_key IS NULL");
}
