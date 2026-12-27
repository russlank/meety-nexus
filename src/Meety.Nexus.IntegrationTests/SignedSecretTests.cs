using System.Net;
using System.Security.Cryptography;
using System.Text;
using Meety.Nexus.Server.Accounts;
using Microsoft.Extensions.Options;

namespace Meety.Nexus.IntegrationTests;

/// <summary>Tokens with the server's signature: forged and unsigned ones are refused, and those of an older key are
/// replaced as devices connect, without signing anybody out.</summary>
public sealed class SignedSecretTests(PostgresServer postgres)
{
    private const string Header = "Nexus-Token";

    /// <summary>Signs from now on; the key of the other tests stays as the older one.</summary>
    private const string NewKey = "bmV3LXRlc3Qtc2lnbmluZy1rZXktbm90LWZvci1wcm9kdWN0aW9u";

    [Fact]
    public async Task TokenOfAnOlderKey_IsReplaced_AndBothWorkMeanwhile()
    {
        await using Scene scene = await RotatedAsync();
        string old = await GiveOlderTokenAsync(scene, scene.Alice.User);
        Assert.Equal(1L, await DevicesOnOlderKeysAsync(scene));

        Accounts.Answer first = await scene.Server.SendAsync(HttpMethod.Get, "/api/v1/me", token: old);
        Assert.Equal(HttpStatusCode.OK, first.Status);
        string replacement = Assert.Single(first.Headers.GetValues(Header));
        Assert.Equal(64, replacement.Length);
        Assert.Equal(0L, await DevicesOnOlderKeysAsync(scene));

        // A request that was on its way with the old token still works, and learns the same replacement.
        Accounts.Answer late = await scene.Server.SendAsync(HttpMethod.Get, "/api/v1/me", token: old);
        Assert.Equal((HttpStatusCode.OK, replacement), (late.Status, Assert.Single(late.Headers.GetValues(Header))));
        Accounts.Answer renewed = await scene.Server.SendAsync(HttpMethod.Get, "/api/v1/me", token: replacement);
        Assert.Equal(HttpStatusCode.OK, renewed.Status);
        Assert.False(renewed.Headers.Contains(Header));
    }

    [Fact]
    public async Task Browser_GetsTheReplacementAsItsCookie()
    {
        await using Scene scene = await RotatedAsync();
        string old = await GiveOlderTokenAsync(scene, scene.Bob.User);
        Accounts.Answer me = await scene.Server.SendAsync(HttpMethod.Get, "/api/v1/me", cookie: $"__Host-nexus-device={old}");
        Assert.Equal(HttpStatusCode.OK, me.Status);
        Assert.False(me.Headers.Contains(Header)); // The page never sees a token.
        string cookie = Assert.Single(me.Headers.GetValues("Set-Cookie")).Split("; ")[0];
        Assert.NotEqual($"__Host-nexus-device={old}", cookie);
        Assert.Equal(HttpStatusCode.OK, (await scene.Server.SendAsync(HttpMethod.Get, "/api/v1/me", cookie: cookie)).Status);
    }

    [Fact]
    public async Task UnsignedToken_FromBeforeSigning_IsRefused_AsAnUnknownOne()
    {
        await using Scene scene = await Scene.CreateAsync(await postgres.CreateDatabaseAsync());
        string unsigned = RunningServer.RandomPart();
        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(unsigned)));
        Assert.Equal(1, await PostgresServer.ExecuteAsync(scene.Connection,
            $"UPDATE devices SET token_hash = '\\x{hash}' WHERE user_id = '{scene.Alice.User}'"));

        Accounts.Answer refused = await scene.Server.SendAsync(HttpMethod.Get, "/api/v1/me", token: unsigned);
        Accounts.Answer unknown = await scene.Server.SendAsync(HttpMethod.Get, "/api/v1/me", token: "wrong");
        Assert.Equal(HttpStatusCode.Unauthorized, refused.Status);
        Assert.Equal((unknown.Status, unknown.Type), (refused.Status, refused.Type));
        Assert.False(refused.Headers.Contains(Header));
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await scene.Server.SendAsync(HttpMethod.Get, "/api/v1/me", cookie: $"__Host-nexus-device={unsigned}")).Status);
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

    [Fact]
    public async Task Update_RemovesDevicesWithUnsignedTokens_AndKeepsTheOthers()
    {
        string connection = await postgres.CreateDatabaseAsync();
        Device bob;
        Guid alice;
        await using (Scene before = await Scene.CreateAsync(connection))
        {
            (alice, bob) = (before.Alice.User, before.Bob);
        }

        // As before this update: the column may be empty, and Alice's device has a token from before signing.
        await PostgresServer.ExecuteAsync(connection, "ALTER TABLE devices ALTER COLUMN token_key DROP NOT NULL");
        Assert.Equal(1, await PostgresServer.ExecuteAsync(connection, $"UPDATE devices SET token_key = NULL WHERE user_id = '{alice}'"));
        Assert.Equal(1, await PostgresServer.ExecuteAsync(connection, "DELETE FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" LIKE '%_UnsignedDevicesRemoved'"));

        await using RunningServer updated = await RunningServer.StartReadyAsync(connection);
        Assert.Equal(0L, await PostgresServer.ReadAsync<long>(connection, $"SELECT count(*) FROM devices WHERE user_id = '{alice}'"));
        Assert.Equal(HttpStatusCode.OK, (await (bob with { Server = updated }).GetAsync("/api/v1/me")).Status);
    }

    /// <summary>A server that signs with <see cref="NewKey"/> and still accepts the key of the other tests.</summary>
    private async Task<Scene> RotatedAsync() => await Scene.CreateAsync(await postgres.CreateDatabaseAsync(), builder =>
    {
        builder.Configuration["Nexus:Secrets:SigningKeys:0"] = NewKey;
        builder.Configuration["Nexus:Secrets:SigningKeys:1"] = RunningServer.SigningKey;
    });

    /// <summary>The device of the user keeps a token of the older key, as after a rotation.</summary>
    private static async Task<string> GiveOlderTokenAsync(Scene scene, Guid user)
    {
        Secrets older = new(Options.Create(new SecretOptions { SigningKeys = [RunningServer.SigningKey] }));
        string token = older.NewToken(SecretPurpose.Device);
        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        Assert.Equal(1, await PostgresServer.ExecuteAsync(scene.Connection,
            $"UPDATE devices SET token_hash = '\\x{hash}', token_key = '{older.CurrentKeyId}' WHERE user_id = '{user}'"));
        return token;
    }

    private static Task<long> DevicesOnOlderKeysAsync(Scene scene) =>
        PostgresServer.ReadAsync<long>(scene.Connection,
            $"SELECT count(*) FROM devices WHERE token_key <> '{new Secrets(Options.Create(new SecretOptions { SigningKeys = [NewKey] })).CurrentKeyId}'");
}
