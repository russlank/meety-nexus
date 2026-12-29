using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Meety.Nexus.Server.Hosting;

/// <summary>The published descriptions of the two APIs in <c>doc/api</c>. A test writes the files and notices
/// every difference; the server hands out the same documents (<see cref="ApiReference"/>).</summary>
internal static class ApiDescription
{
    /// <param name="services">The services of the server.</param>
    /// <param name="name">Of the document.</param>
    /// <param name="info">Title, version and text.</param>
    /// <param name="signInName">Of a device or an administrator.</param>
    /// <param name="signIn">How a request says who it is from.</param>
    /// <param name="entrance">Only what exists there.</param>
    /// <param name="path">Only what is below this path, without a leading slash.</param>
    public static void AddApiDescription(
        this IServiceCollection services, string name, OpenApiInfo info, string signInName, OpenApiSecurityScheme signIn, Entrance entrance, string path) =>
        services.AddOpenApi(name, options =>
        {
            options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
            options.ShouldInclude = description =>
                description.ActionDescriptor.EndpointMetadata.OfType<EntranceMetadata>().LastOrDefault()?.Entrance.HasFlag(entrance) == true
                && description.RelativePath?.StartsWith(path, StringComparison.Ordinal) == true;
            options.AddDocumentTransformer((document, context, _) =>
            {
                document.Info = info;

                // The operations' groups, without the application's name (see the operation transformer below).
                string application = context.ApplicationServices.GetRequiredService<IHostEnvironment>().ApplicationName;
                List<OpenApiTag> tags = [.. (document.Tags ?? new HashSet<OpenApiTag>()).Where(tag => tag.Name != application)];
                IEnumerable<string> used = (document.Paths ?? []).Values.SelectMany(path => path.Operations?.Values.AsEnumerable() ?? [])
                    .SelectMany(operation => operation.Tags ?? new HashSet<OpenApiTagReference>()).Select(tag => tag.Name!);
                tags.AddRange(used.Distinct().Where(name => tags.All(tag => tag.Name != name)).Select(name => new OpenApiTag { Name = name }));
                document.Tags = new HashSet<OpenApiTag>(tags);
                document.Servers = [];
                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme> { [signInName] = signIn };
                foreach ((string schemaName, IOpenApiSchema schema) in document.Components.Schemas ?? new Dictionary<string, IOpenApiSchema>())
                {
                    Correct((OpenApiSchema)schema, isRequest: schemaName.EndsWith("Request", StringComparison.Ordinal));
                }

                return Task.CompletedTask;
            });
            options.AddOperationTransformer((operation, context, _) =>
            {
                IList<object> metadata = context.Description.ActionDescriptor.EndpointMetadata;

                // A request written as a lambda is put in a group named after the application, which is another one in
                // the tests. It belongs to the class that maps it, like the others.
                string application = context.ApplicationServices.GetRequiredService<IHostEnvironment>().ApplicationName;
                if (operation.Tags?.Any(tag => tag.Name == application) == true && metadata.OfType<MethodInfo>().FirstOrDefault()?.DeclaringType is { } type)
                {
                    while (type.Name.StartsWith('<') && type.DeclaringType is { } outer)
                    {
                        type = outer;
                    }

                    operation.Tags = new HashSet<OpenApiTagReference> { new(type.Name, context.Document) };
                }
                if (!metadata.OfType<IAllowAnonymous>().Any())
                {
                    operation.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(signInName, context.Document)] = [] }];
                }

                return Task.CompletedTask;
            });
        });

    private static void Correct(OpenApiSchema schema, bool isRequest)
    {
        if (schema.Enum is { Count: > 0 } values)
        {
            schema.Type = JsonSchemaType.String;
            schema.Enum = [.. values.Where(value => value?.GetValueKind() is JsonValueKind.String)]; // "or null" stands where it is used.
        }

        schema.Description = Words(schema.Description);
        foreach ((string name, IOpenApiSchema property) in schema.Properties?.ToArray() ?? [])
        {
            property.Description = Words(property.Description);

            // The generator does not see that the values of a dictionary can be null. In requests that removes them.
            if (isRequest && property.AdditionalProperties is OpenApiSchema { Type: { } valueType } value)
            {
                value.Type = valueType | JsonSchemaType.Null;
            }

            // The server reads a missing value as null to answer with a problem. It is required all the same.
            if (isRequest && schema.Required?.Contains(name) == true)
            {
                if (property is OpenApiSchema { Type: { } type } own)
                {
                    own.Type = type & ~JsonSchemaType.Null;
                }
                else if (property.OneOf?.OfType<OpenApiSchemaReference>().SingleOrDefault() is { } reference)
                {
                    schema.Properties![name] = reference;
                }
            }
        }
    }

    /// <summary>The comments in the code are broken into lines.</summary>
    private static string? Words(string? text) => text is null ? null : string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
