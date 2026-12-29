using System.Net;
using System.Text;
using Meety.Nexus.Server.Messaging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Meety.Nexus.UnitTests;

public sealed class LinkPreviewTests
{
    [Theory]
    [InlineData("See https://example.com/a.", "https://example.com/a")]
    [InlineData("(https://en.wikipedia.org/wiki/Rust_(programming_language))", "https://en.wikipedia.org/wiki/Rust_(programming_language)")]
    [InlineData("[docs](https://example.com/docs) and http://example.org", "https://example.com/docs http://example.org")]
    [InlineData("**https://example.com/x**", "https://example.com/x")]
    [InlineData("https://a.example https://a.example", "https://a.example")]
    public void Addresses_InTextOrder_WithoutTheSentenceAround(string text, string expected) =>
        Assert.Equal(expected, string.Join(' ', LinkAddresses.Find(text, 3)));

    [Theory]
    [InlineData("`https://example.com`")]
    [InlineData("```\nhttps://example.com\n```")]
    [InlineData("ftp://example.com and javascript:alert(1)")]
    [InlineData("xhttps://example.com")]
    public void NoAddresses_InCodeOrOfOtherKinds(string text) => Assert.Empty(LinkAddresses.Find(text, 3));

    [Fact]
    public void Addresses_AtMostTheLimit() =>
        Assert.Equal(3, LinkAddresses.Find("https://a.example https://b.example https://c.example https://d.example", 3).Count);

    [Fact]
    public void Page_OpenGraphFirst_EntitiesDecoded_ImageMadeAbsolute()
    {
        const string html = """
            <html><head><title>Plain</title>
            <meta name="description" content="Plain description">
            <meta property="og:title" content="Rock &amp; roll">
            <meta content='Said &quot;hi&quot;' property='og:description'>
            <meta property="og:site_name" content="Example">
            <meta property="og:image" content="/pictures/a.png">
            </head><body><meta property="og:title" content="Not this"></body></html>
            """;
        LinkPreviewFetcher.PageFacts facts = LinkPreviewFetcher.Read(html, new Uri("https://example.com/post/1"));
        Assert.Equal("Rock & roll", facts.Title);
        Assert.Equal("Said \"hi\"", facts.Description);
        Assert.Equal("Example", facts.Site);
        Assert.Equal(new Uri("https://example.com/pictures/a.png"), facts.Image);
    }

    [Fact]
    public void Page_PlainTitleAndDescription_WhenNothingElse()
    {
        LinkPreviewFetcher.PageFacts facts = LinkPreviewFetcher.Read(
            "<head><title>\n  A   page\n</title><meta name=description content=Short></head>", new Uri("https://example.com/"));
        Assert.Equal("A page", facts.Title);
        Assert.Equal("Short", facts.Description);
        Assert.Null(facts.Image);
    }

    [Fact]
    public void Page_LongTitle_IsCut()
    {
        string title = new('a', 400);
        LinkPreviewFetcher.PageFacts facts = LinkPreviewFetcher.Read($"<title>{title}</title>", new Uri("https://example.com/"));
        Assert.Equal(300, facts.Title!.Length);
        Assert.EndsWith("…", facts.Title, StringComparison.Ordinal);
    }

    [Fact]
    public void Page_ImageOfAnotherScheme_IsLeftOut() =>
        Assert.Null(LinkPreviewFetcher.Read("<meta property=\"og:image\" content=\"javascript:alert(1)\">", new Uri("https://example.com/")).Image);

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("172.16.0.1")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")]
    [InlineData("100.64.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("224.0.0.1")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("fd00::1")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("64:ff9b::a00:1")]
    public void Connections_ToInnerAddresses_AreRefused(string address) =>
        Assert.False(LinkPreviewFetcher.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("93.184.215.14")]
    [InlineData("1.1.1.1")]
    [InlineData("2606:4700:4700::1111")]
    [InlineData("::ffff:1.1.1.1")]
    public void Connections_ToPublicAddresses_AreAllowed(string address) =>
        Assert.True(LinkPreviewFetcher.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("settings.json", "{\"a\": 1}", "json")]
    [InlineData("notes.txt", "hello", "text")]
    [InlineData("Dockerfile", "FROM alpine", "dockerfile")]
    [InlineData("run", "#!/bin/sh\necho hi", "sh")]
    [InlineData("data", "[1, 2]", "json")]
    [InlineData("page", "<!doctype html><p>", "html")]
    public void TextFiles_GetALanguage(string name, string content, string expected) =>
        Assert.Equal(expected, TextFiles.LanguageOf(Encoding.UTF8.GetBytes(content), true, name));

    [Theory]
    [InlineData("video/mp4", false)]
    [InlineData("application/pdf", false)]
    [InlineData("application/octet-stream", true)]
    [InlineData("text/html", true)]
    [InlineData("application/ld+json", true)]
    public void OnlyTextOrUnknownTypes_AreLookedAtForText(string type, bool looked) =>
        Assert.Equal(looked, TextFiles.MayBeText(type));

    [Fact]
    public void BinaryFiles_GetNone() =>
        Assert.Null(TextFiles.LanguageOf([0x50, 0x4b, 0x03, 0x04, 0x00, 0x01], true, "a.zip"));

    [Fact]
    public void TextCutInACharacter_StillText_WhenNotComplete()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("ab€");
        Assert.Equal("text", TextFiles.LanguageOf(bytes.AsSpan(0, bytes.Length - 1), false, "a.txt"));
        Assert.Null(TextFiles.LanguageOf(bytes.AsSpan(0, bytes.Length - 1), true, "a.txt"));
    }

    [Fact]
    public async Task Page_TagsAfterLargeScripts_AreRead_AndTheAgentNamesAPreviewClient()
    {
        string page = $"<html><head><script>{new string('x', 900 * 1024)}</script>"
            + "<meta property=\"og:title\" content=\"A video\"></head></html>";
        using LargePage site = new(page);
        using LinkPreviewFetcher fetcher = new(NullLogger<LinkPreviewFetcher>.Instance, site);

        FetchedPreview? preview = await fetcher.FetchAsync(new Uri("https://video.example/watch"), TestContext.Current.CancellationToken);

        Assert.Equal("A video", preview?.Title);
        Assert.Contains("facebookexternalhit", site.Agent, StringComparison.Ordinal);
    }

    private sealed class LargePage(string html) : HttpMessageHandler
    {
        public string Agent { get; private set; } = "";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Agent = request.Headers.UserAgent.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StringContent(html, Encoding.UTF8, "text/html"),
            });
        }
    }
}
