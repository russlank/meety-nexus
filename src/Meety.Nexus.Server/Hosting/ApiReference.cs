using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Meety.Nexus.Server.AdminApi;
using Meety.Nexus.Server.ClientApi;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Scalar.AspNetCore;

namespace Meety.Nexus.Server.Hosting;

/// <summary>The descriptions of the two APIs, each only at its own entrance and always there: the client API's at
/// <c>/api/openapi/v1.json</c>, the Admin API's at <c>/admin/openapi/v1.json</c>. They are the documents in
/// <c>doc/api</c> of this version. Their reference pages (Scalar) at <c>/api/reference</c> and
/// <c>/admin/reference</c> exist only when <c>Nexus:ApiReferencePages</c> is true. Neither needs a sign-in;
/// trying a request on a page needs one, and the request goes to this server only.
/// <para>The pages load their script from this server (embedded in the package): no CDN, no web fonts.
/// Telemetry, the AI chat and MCP integration are turned off.</para></summary>
internal static partial class ApiReference
{
    public const string ClientRoot = "/api";
    public const string AdminRoot = Entrances.AdministrationPath;
    public const string DocumentName = "v1";

    /// <summary>The page and its own files.</summary>
    private sealed record PageMetadata;

    public static string DocumentPath(string root) => $"{root}/openapi/{DocumentName}.json";

    public static string PagePath(string root) => $"{root}/reference";

    public static void MapApiReference(this WebApplication app)
    {
        Map(app, Entrance.Client, ClientApiDescription.Name, ClientRoot, "Meety Nexus Client API", "Device");
        Map(app, Entrance.Admin, AdminApiDescription.Name, AdminRoot, "Meety Nexus Admin API", "Administrator");
    }

    /// <summary>Takes the pages away while they are off, and lets the start script of a page run: for that one HTML
    /// answer the policy allows its inline scripts by their SHA-256, and styles inline, which the page sets while it
    /// runs. No <c>'unsafe-inline'</c> for scripts; every other answer keeps the site-wide policy.</summary>
    public static void UseApiReference(this WebApplication app) => app.Use(async (context, next) =>
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<PageMetadata>() is null)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        if (!context.RequestServices.GetRequiredService<IOptions<NexusOptions>>().Value.ApiReferencePages)
        {
            context.SetEndpoint(null);
            await next(context).ConfigureAwait(false);
            return;
        }

        // The page itself, not its script files.
        if (!HttpMethods.IsGet(context.Request.Method) || context.Request.Path.Value?.Split('/')[^1].Contains('.', StringComparison.Ordinal) != false)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        Stream body = context.Response.Body;
        using MemoryStream page = new();
        context.Response.Body = page;
        try
        {
            await next(context).ConfigureAwait(false);
        }
        finally
        {
            context.Response.Body = body;
        }

        if (context.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true)
        {
            Pages.Policy(context, PagePolicy(Encoding.UTF8.GetString(page.ToArray())));
        }

        context.Response.ContentLength = page.Length;
        page.Position = 0;
        await page.CopyToAsync(body, context.RequestAborted).ConfigureAwait(false);
    });

    /// <summary>The site-wide policy with the SHA-256 of each inline script in <paramref name="html"/> and inline styles.</summary>
    internal static string PagePolicy(string html)
    {
        string hashes = string.Concat(InlineScript().Matches(html)
            .Select(match => $" 'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(match.Groups["body"].Value)))}'")
            .Distinct(StringComparer.Ordinal));
        return Pages.ContentSecurityPolicy
            .Replace("script-src 'self'", "script-src 'self'" + hashes, StringComparison.Ordinal)
            .Replace("style-src 'self'", "style-src 'self' 'unsafe-inline'", StringComparison.Ordinal);
    }

    private static void Map(WebApplication app, Entrance entrance, string name, string root, string title, string signIn)
    {
        // The same for every request: made once, when it is first asked for.
        Lazy<Task<string>> document = new(() => DescribeAsync(app.Services, name));
        app.MapGet(DocumentPath(root), async () => Results.Text(await document.Value.ConfigureAwait(false), "application/json", Encoding.UTF8))
            .At(entrance).AllowAnonymous().ExcludeFromDescription();

        app.MapScalarApiReference(PagePath(root), options => options
                .WithTitle(title)
                .WithOpenApiRoutePattern($"{root}/openapi/{{documentName}}.json")
                .AddDocument(DocumentName, title)
                .AddPreferredSecuritySchemes(signIn)
                .WithDefaultHttpClient(ScalarTarget.Shell, ScalarClient.Curl)
                .DisableTelemetry()
                .DisableAgent()
                .DisableMcp()
                .HideDeveloperTools())
            .At(entrance).AllowAnonymous().WithMetadata(new PageMetadata());
    }

    /// <summary>Written as the test writes <c>doc/api</c>.</summary>
    private static async Task<string> DescribeAsync(IServiceProvider services, string name)
    {
        OpenApiDocument document = await services.GetRequiredKeyedService<IOpenApiDocumentProvider>(name)
            .GetOpenApiDocumentAsync(CancellationToken.None).ConfigureAwait(false);
        using StringWriter text = new(CultureInfo.InvariantCulture) { NewLine = "\n" };
        document.SerializeAsV31(new OpenApiJsonWriter(text));
        return text.ToString().ReplaceLineEndings("\n").TrimEnd() + "\n";
    }

    [GeneratedRegex(@"<script(?![^>]*\bsrc\s*=)[^>]*>(?<body>.*?)</script>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex InlineScript();
}
