using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;

namespace JV.ResultUtilities.AspNetCore;

/// <summary>
/// One failed validation message as it appears in the <c>validation</c> extension of the problem body.
/// </summary>
/// <param name="Key">The stable translation key, e.g. <c>Backtest.NotFound</c>. Branch on this, never on <paramref name="Message"/>.</param>
/// <param name="Field">
/// The field the message failed on (<c>ValidationMessage.Field</c>: its <c>AtField</c> field, else its key's field
/// parameter value, else its key's <c>FieldName</c>) in <see cref="ResultProblemDetailsOptions.FieldFormat"/>, or
/// null. A field parameter the key marks sensitive carries <c>"***"</c>.
/// </param>
/// <param name="Message">The translated, human-readable text.</param>
/// <param name="Parameters">
/// Raw parameter values keyed by the names declared on the key. A parameter the key marks sensitive carries
/// <c>"***"</c> (<c>ValidationParameter.RedactedValue</c>) instead of its value.
/// </param>
public sealed record ValidationProblemEntry(
    string Key,
    string? Field,
    string Message,
    IReadOnlyDictionary<string, object?> Parameters)
{
    /// <summary>
    /// The machine-readable code the message's key declares with <c>WithProblemCode</c>, e.g. <c>rate_limited</c>.
    /// Left out of the JSON when the key declares none, so a body without codes is unchanged.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Code { get; init; }
}

/// <summary>
/// The wire shape <see cref="ResultExceptionHandler"/> writes, for documentation and OpenAPI typing:
/// <c>[ProducesResponseType&lt;ResultProblemDetails&gt;(400)]</c>, or <c>AddResultProblemDetailsOpenApi()</c> from
/// JV.ResultUtilities.AspNetCore.OpenApi for every error response without a body type. The handler itself writes a plain
/// <see cref="ProblemDetails"/> and fills <see cref="ProblemDetails.Extensions"/>, because the
/// framework's ProblemDetails writer serialises the base type; the properties here mirror those
/// extension members one-to-one.
/// </summary>
public class ResultProblemDetails : ProblemDetails
{
    /// <summary>
    /// Server-side trace id: the 32-hex W3C trace id when an Activity is current, else the request id.
    /// <see cref="ResultProblemDetailsOptions.TraceIdFormat"/> switches it to the full <c>traceparent</c>.
    /// </summary>
    public string? TraceId { get; set; }

    /// <summary>ASP.NET Core's request identifier.</summary>
    public string? RequestId { get; set; }

    /// <summary>Field name → translated messages, in ASP.NET's <c>ValidationProblemDetails</c> shape.</summary>
    public IDictionary<string, string[]>? Errors { get; set; }

    /// <summary>One entry per validation message, lossless.</summary>
    public IReadOnlyList<ValidationProblemEntry>? Validation { get; set; }

    /// <summary>
    /// The machine-readable code (<c>WithProblemCode</c>) of the message whose key decided the status; absent
    /// when that key declares none.
    /// </summary>
    public string? Code { get; set; }
}
