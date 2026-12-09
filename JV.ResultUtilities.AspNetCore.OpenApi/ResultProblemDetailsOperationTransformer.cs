using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace JV.ResultUtilities.AspNetCore;

/// <summary>
/// Documents each 4xx and 5xx response of an operation that declares no body type, or the framework's plain
/// <see cref="ProblemDetails"/>, as <c>application/problem+json</c> with the <see cref="ResultProblemDetails"/>
/// schema: the body <c>ResultExceptionHandler</c>, <c>ToProblemResult()</c>, <c>WithResultValidation()</c> and
/// <c>ResultProblem()</c> write. <c>[ProducesResponseType(404)]</c>, <c>.Produces(404)</c> and
/// <c>.ProducesProblem(404)</c> all qualify. A response that declares any other type, including
/// <see cref="HttpValidationProblemDetails"/>, keeps its schema. The schema is the component
/// <c>ResultProblemDetails</c>, and every retyped response references it.
/// <para>
/// <see cref="ResultProblemDetailsOpenApiServiceCollectionExtensions.AddResultProblemDetailsOpenApi"/> registers it
/// on every OpenAPI document; <c>options.AddOperationTransformer(new ResultProblemDetailsOperationTransformer())</c>
/// registers it on one.
/// </para>
/// </summary>
public sealed class ResultProblemDetailsOperationTransformer : IOpenApiOperationTransformer
{
    private const string SchemaId = nameof(ResultProblemDetails);
    private const string ProblemContentType = "application/problem+json";

    public async Task TransformAsync(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);

        IOpenApiSchema? schema = null;
        foreach (var responseType in context.Description.SupportedResponseTypes)
        {
            if (!DescribesProblem(responseType))
                continue;
            if (operation.Responses?.GetValueOrDefault(responseType.StatusCode.ToString(CultureInfo.InvariantCulture)) is not OpenApiResponse response)
                continue;

            schema ??= await ResultProblemSchemaAsync(context, cancellationToken);
            Retype(response, schema);
        }
    }

    // A 4xx/5xx with no body type, or with the framework's base ProblemDetails, which ResultProblemDetails extends.
    private static bool DescribesProblem(ApiResponseType responseType) =>
        responseType is { IsDefaultResponse: false, StatusCode: >= 400 and <= 599 }
        && (responseType.Type is null || responseType.Type == typeof(void) || responseType.Type == typeof(ProblemDetails));

    private static async Task<IOpenApiSchema> ResultProblemSchemaAsync(
        OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var schema = await context.GetOrCreateSchemaAsync(typeof(ResultProblemDetails), null, cancellationToken);
        if (context.Document is null)
            return schema;

        context.Document.AddComponent(SchemaId, schema);
        return new OpenApiSchemaReference(SchemaId, context.Document);
    }

    // Every media type the response lists carries the problem body, and application/problem+json is always listed.
    private static void Retype(OpenApiResponse response, IOpenApiSchema schema)
    {
        response.Content ??= new Dictionary<string, IOpenApiMediaType>();
        foreach (var contentType in response.Content.Keys.ToArray())
            response.Content[contentType] = WithSchema(response.Content[contentType], schema);

        response.Content.TryAdd(ProblemContentType, new OpenApiMediaType { Schema = schema });
    }

    // A media type the response owns keeps its examples and encoding; a referenced one is replaced, not edited.
    private static OpenApiMediaType WithSchema(IOpenApiMediaType mediaType, IOpenApiSchema schema)
    {
        if (mediaType is not OpenApiMediaType owned)
            return new OpenApiMediaType { Schema = schema };

        owned.Schema = schema;
        return owned;
    }
}
