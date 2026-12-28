using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Meety.Nexus.Server.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Meety.Nexus.IntegrationTests;

/// <summary>Link previews: the server fetches the page and its picture once, members see them, and nothing is fetched while they
/// are switched off.</summary>
public sealed class LinkPreviewTests(PostgresServer postgres)
{
    [Fact]
    public async Task Preview_IsFetchedOnce_AndShownToMembers_WithItsPicture()
    {
        using Site site = new();
        await using Scene scene = await SceneAsync(site, enabled: true);
        Guid id = await DirectAsync(scene);
        await SendAsync(scene.Alice, id, "Look: https://news.example/story and `https://code.example`");
        await SendAsync(scene.Bob, id, "Seen https://news.example/story");

        JsonElement preview = await PreviewAsync(scene.Bob, id);
        Assert.Equal(("Big news", "What happened", "News", true, 640), (preview.GetProperty("title").GetString(),
            preview.GetProperty("description").GetString(), preview.GetProperty("site").GetString(), preview.GetProperty("image").GetBoolean(),
            preview.GetProperty("imageWidth").GetInt32()));
        Assert.Equal(["https://news.example/story", "https://news.example/picture.png"], site.Asked); // Once, for both messages.

        Guid previewId = preview.GetProperty("id").GetGuid();
        using HttpResponseMessage image = await FetchAsync(scene, scene.Bob.Token, $"/api/v1/conversations/{id}/previews/{previewId}/image");
        Assert.Equal((HttpStatusCode.OK, "image/png"), (image.StatusCode, image.Content.Headers.ContentType?.MediaType));
        using HttpResponseMessage stranger = await FetchAsync(scene, scene.Carol.Token, $"/api/v1/conversations/{id}/previews/{previewId}/image");
        Assert.Equal(HttpStatusCode.NotFound, stranger.StatusCode);
    }

    [Fact]
    public async Task SwitchedOff_NothingIsFetched_OrKept()
    {
        using Site site = new();
        await using Scene scene = await SceneAsync(site, enabled: false);
        Guid id = await DirectAsync(scene);
        await SendAsync(scene.Alice, id, "https://news.example/story");
        await Task.Delay(1000, TestContext.Current.CancellationToken);
        Assert.Empty(site.Asked);
        Assert.Equal(0L, await scene.CountAsync("link_previews"));
    }

    private async Task<Scene> SceneAsync(Site site, bool enabled) =>
        await Scene.CreateAsync(await postgres.CreateDatabaseAsync(), builder =>
        {
            builder.Configuration.AddInMemoryCollection([new("Nexus:LinkPreviews:Enabled", enabled ? "true" : "false")]);
            builder.Services.AddSingleton(_ => new LinkPreviewFetcher(NullLogger<LinkPreviewFetcher>.Instance, site));
        });

    private static async Task<Guid> DirectAsync(Scene scene) =>
        (await scene.Alice.PostAsync("/api/v1/conversations", new { kind = "direct", with = scene.Bob.User })).Body.GetProperty("id").GetGuid();

    private static async Task SendAsync(Device device, Guid id, string text) =>
        Assert.Equal(HttpStatusCode.Created, (await device.PostAsync($"/api/v1/conversations/{id}/messages", new { requestId = Guid.NewGuid(), text })).Status);

    /// <summary>Of the first message, once the worker has fetched it.</summary>
    private static async Task<JsonElement> PreviewAsync(Device device, Guid id)
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(20));
        while (true)
        {
            JsonElement[] messages = [.. (await device.GetAsync($"/api/v1/conversations/{id}/messages")).Body.GetProperty("messages").EnumerateArray()];
            if (messages.Length == 2 && messages.All(message => message.GetProperty("previews").GetArrayLength() == 1))
            {
                return messages[0].GetProperty("previews")[0];
            }

            await Task.Delay(100, limit.Token);
        }
    }

    private static async Task<HttpResponseMessage> FetchAsync(Scene scene, string token, string path)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, new Uri(path, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await scene.Server.Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>A site with one page and its picture.</summary>
    private sealed class Site : HttpMessageHandler
    {
        private readonly Lock _gate = new();
        private readonly List<string> _asked = [];

        public IReadOnlyList<string> Asked
        {
            get
            {
                lock (_gate)
                {
                    return [.. _asked];
                }
            }
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string address = request.RequestUri!.ToString();
            lock (_gate)
            {
                _asked.Add(address);
            }

            HttpResponseMessage answer = address switch
            {
                "https://news.example/story" => new(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """<html><head><meta property="og:title" content="Big news"><meta property="og:description" content="What happened">"""
                        + """<meta property="og:site_name" content="News"><meta property="og:image" content="/picture.png"></head></html>""",
                        Encoding.UTF8, "text/html"),
                },
                "https://news.example/picture.png" => new(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(PictureTests.Png(640, 320)) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } },
                },
                _ => new(HttpStatusCode.NotFound),
            };
            answer.RequestMessage = request;
            return Task.FromResult(answer);
        }
    }
}
