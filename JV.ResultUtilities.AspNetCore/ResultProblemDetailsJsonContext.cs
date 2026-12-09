using System.Text.Json;
using System.Text.Json.Serialization;

namespace JV.ResultUtilities.AspNetCore;

/// <summary>
/// Source-generated JSON metadata for what <see cref="ResultProblemDetailsFactory"/> puts in
/// <c>ProblemDetails.Extensions</c>: the <c>errors</c> dictionary, the <c>validation</c> entries, and
/// the raw parameter types a <c>ValidationParameter</c> accepts. The framework's ProblemDetails writer
/// resolves each extension value by its runtime type, and under Native AOT there is no reflection
/// fallback, so without this context every body with those extensions fails to serialize. It also covers
/// <see cref="ResultProblemDetails"/>, whose metadata an OpenAPI document builds the schema from.
/// <para>
/// An enum, a custom type, or a lenient message's surplus value cannot be listed here. Under Native AOT
/// the app adds those types to its own <see cref="JsonSerializerContext"/>; without one, writing the body
/// throws <see cref="NotSupportedException"/> and the request answers 500.
/// </para>
/// </summary>
[JsonSerializable(typeof(ResultProblemDetails))]
[JsonSerializable(typeof(ValidationProblemEntry[]))]
[JsonSerializable(typeof(Dictionary<string, string[]>))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(byte))]
[JsonSerializable(typeof(sbyte))]
[JsonSerializable(typeof(short))]
[JsonSerializable(typeof(ushort))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(uint))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(ulong))]
[JsonSerializable(typeof(float))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(decimal))]
[JsonSerializable(typeof(Guid))]
[JsonSerializable(typeof(DateTime))]
[JsonSerializable(typeof(DateTimeOffset))]
[JsonSerializable(typeof(DateOnly))]
[JsonSerializable(typeof(TimeOnly))]
[JsonSerializable(typeof(TimeSpan))]
[JsonSerializable(typeof(Uri))]
internal sealed partial class ResultProblemDetailsJsonContext : JsonSerializerContext
{
    /// <summary>
    /// Appends this context to the resolver chain once. Appended, so a resolver the app put in the chain
    /// (its own context, or the reflection resolver on the JIT) answers first for any type both know.
    /// </summary>
    internal static void AppendTo(JsonSerializerOptions options)
    {
        if (options.TypeInfoResolverChain.Contains(Default))
            return;

        options.TypeInfoResolverChain.Add(Default);
    }
}
