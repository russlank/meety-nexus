using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Meety.Nexus.Server.Hosting;
using Microsoft.Extensions.Configuration;

namespace Meety.Nexus.IntegrationTests;

/// <summary>The descriptions of the two APIs and their reference pages: where they exist, that they are the published
/// files, and the page's script policy and privacy settings.</summary>
public sealed partial class ApiReferenceTests(PostgresServer postgres)
{
    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Documents_AreThePublishedFiles_EachOnlyAtItsOwnEntrance()
    {
        await using RunningServer server = await StartAsync(pages: null);

        foreach ((HttpClient where, string root, string file) in new[]
        {
            (server.Client, ApiReference.ClientRoot, "client-openapi-v1.json"), (server.Admin, ApiReference.AdminRoot, "admin-openapi-v1.json"),
        })
        {
            using HttpResponseMessage document = await where.GetAsync(ApiReference.DocumentPath(root), Cancelled);
            Assert.Equal(HttpStatusCode.OK, document.StatusCode);
            Assert.Equal("application/json", document.Content.Headers.ContentType?.MediaType);
            string published = await File.ReadAllTextAsync(Path.Combine(ApiDescriptionTests.Root(), "doc", "api", file), Cancelled);
            Assert.Equal(published.ReplaceLineEndings("\n"), await document.Content.ReadAsStringAsync(Cancelled));
        }

        using HttpResponseMessage adminAtClient = await server.Client.GetAsync(ApiReference.DocumentPath(ApiReference.AdminRoot), Cancelled);
        using HttpResponseMessage clientAtAdmin = await server.Admin.GetAsync(ApiReference.DocumentPath(ApiReference.ClientRoot), Cancelled);
        Assert.Equal(HttpStatusCode.NotFound, adminAtClient.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, clientAtAdmin.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    public async Task PagesOff_DocumentsOnly(string? pages)
    {
        await using RunningServer server = await StartAsync(pages);

        foreach ((HttpClient where, string root) in new[] { (server.Client, ApiReference.ClientRoot), (server.Admin, ApiReference.AdminRoot) })
        {
            foreach (string path in new[] { ApiReference.PagePath(root), ApiReference.PagePath(root) + "/", ApiReference.PagePath(root) + "/scalar.js" })
            {
                using HttpResponseMessage answer = await where.GetAsync(path, Cancelled);
                Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
            }
        }
    }

    [Fact]
    public async Task PagesOn_EachAtItsOwnEntrance_WithItsScriptHashesOnlyAndPrivacySettings()
    {
        await using RunningServer server = await StartAsync("true");

        foreach ((HttpClient where, HttpClient other, string root) in new[]
        {
            (server.Client, server.Admin, ApiReference.ClientRoot), (server.Admin, server.Client, ApiReference.AdminRoot),
        })
        {
            string pagePath = ApiReference.PagePath(root) + "/";
            using HttpResponseMessage redirect = await where.GetAsync(ApiReference.PagePath(root), Cancelled);
            using HttpResponseMessage page = await where.GetAsync(pagePath, Cancelled);
            using HttpResponseMessage script = await where.GetAsync(pagePath + "scalar.js", Cancelled);
            using HttpResponseMessage elsewhere = await other.GetAsync(pagePath, Cancelled);
            using HttpResponseMessage document = await where.GetAsync(ApiReference.DocumentPath(root), Cancelled);

            Assert.Equal(pagePath, redirect.RequestMessage?.RequestUri?.AbsolutePath); // Led to the page.
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.Equal(HttpStatusCode.OK, script.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, elsewhere.StatusCode);
            string html = await page.Content.ReadAsStringAsync(Cancelled);

            // Every inline script by its own hash; scripts stay closed to everything else. Styles are set while the page runs.
            string[] parts = [.. page.Headers.GetValues("Content-Security-Policy").Single().Split(';').Select(part => part.Trim())];
            string[] inline = [.. InlineScript().Matches(html).Select(match => match.Groups["body"].Value)];
            Assert.NotEmpty(inline);
            Assert.Equal(
                "script-src 'self' " + string.Join(' ', inline.Select(body => $"'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(body)))}'")),
                parts.Single(part => part.StartsWith("script-src ", StringComparison.Ordinal)));
            Assert.Equal("style-src 'self' 'unsafe-inline'", parts.Single(part => part.StartsWith("style-src ", StringComparison.Ordinal)));
            Assert.Contains("frame-ancestors 'none'", parts);
            Assert.Contains("connect-src 'self'", parts);
            Assert.StartsWith("default-src 'none'; script-src 'self'; style-src 'self';", document.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);

            // No telemetry, no AI chat, no MCP, no developer tools, nothing from other origins; the document comes from this server.
            Assert.Contains("\"telemetry\":false", html, StringComparison.Ordinal);
            Assert.Contains("\"agent\":{\"disabled\":true}", html, StringComparison.Ordinal);
            Assert.Contains("\"mcp\":{\"disabled\":true}", html, StringComparison.Ordinal);
            Assert.Contains("\"showDeveloperTools\":\"never\"", html, StringComparison.Ordinal);
            Assert.Contains($"\"url\":\"{ApiReference.DocumentPath(root).TrimStart('/')}\"", html, StringComparison.Ordinal);
            Assert.DoesNotMatch("(src|href)=\"https?://", html);
        }
    }

    private async Task<RunningServer> StartAsync(string? pages) => await RunningServer.StartReadyAsync(
        await postgres.CreateDatabaseAsync(),
        configure: pages is null ? null : builder => builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Nexus:ApiReferencePages"] = pages }));

    [GeneratedRegex(@"<script(?![^>]*\bsrc\s*=)[^>]*>(?<body>.*?)</script>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex InlineScript();
}
