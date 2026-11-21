using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Jmac.Api;

/// <summary>
/// Descriptions come from XML doc comments, which keep the source file's line breaks: a summary written
/// on several lines would read "\r\n" on Windows and "\n" on Linux. Normalizing them keeps the committed
/// OpenAPI document the same on every machine (CI checks that it is current).
/// </summary>
internal static class OpenApiLineEndings
{
    public static OpenApiOptions NormalizeLineEndings(this OpenApiOptions options)
    {
        options.AddSchemaTransformer((schema, _, _) =>
        {
            if (schema.Description is { } description)
            {
                schema.Description = description.ReplaceLineEndings("\n");
            }

            return Task.CompletedTask;
        });
        options.AddOperationTransformer((operation, _, _) =>
        {
            operation.Summary = operation.Summary?.ReplaceLineEndings("\n");
            operation.Description = operation.Description?.ReplaceLineEndings("\n");
            foreach (var parameter in operation.Parameters ?? [])
            {
                if (parameter is OpenApiParameter concrete && concrete.Description is { } text)
                {
                    concrete.Description = text.ReplaceLineEndings("\n");
                }
            }

            if (operation.RequestBody is OpenApiRequestBody body && body.Description is { } bodyText)
            {
                body.Description = bodyText.ReplaceLineEndings("\n");
            }

            foreach (var response in (operation.Responses ?? []).Values)
            {
                if (response is OpenApiResponse concreteResponse && concreteResponse.Description is { } responseText)
                {
                    concreteResponse.Description = responseText.ReplaceLineEndings("\n");
                }
            }

            return Task.CompletedTask;
        });
        return options;
    }
}
