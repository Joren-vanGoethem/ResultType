using System.Net;
using System.Reflection;
using JV.ResultUtilities;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

/// <summary>
/// Pins issue #43 in the core: <c>WithProblemCode</c>, <c>WithResponseHeader</c> and <c>WithRetryAfter</c> are
/// well-known key metadata that every other builder keeps, in either order, and
/// <c>message.ResolveResponseHeaders()</c> renders them.
/// </summary>
public class ProblemMetadataTests
{
    private static readonly ValidationKeyDefinition Limited = ValidationKeyDefinition.Create("Api.RateLimited");

    // Same discovery as KeyBuilderOrderIndependenceTests, so a parameter builder added later is covered.
    private static readonly MethodInfo[] ParameterBuilders = typeof(TranslationKeyBuilderExtensions)
        .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Where(m => !m.IsGenericMethodDefinition // WithEnumParameter<TEnum> takes a type argument; EnumLikeParameterTests covers it
                    && m.Name.StartsWith("With", StringComparison.Ordinal)
                    && m.Name.EndsWith("Parameter", StringComparison.Ordinal)
                    && m.ReturnType == typeof(ValidationKeyDefinition))
        .ToArray();

    private static readonly Dictionary<string, Func<ValidationKeyDefinition, ValidationKeyDefinition>> OtherBuilders =
        BuildOtherBuilders();

    private static readonly Dictionary<string, Func<ValidationKeyDefinition, ValidationKeyDefinition>> NewBuilders = new()
    {
        ["WithProblemCode"] = key => key.WithProblemCode("rate_limited"),
        ["WithResponseHeader"] = key => key.WithResponseHeader("X-Policy", "per-user"),
        ["WithResponseHeader(Func)"] = key => key.WithResponseHeader("X-Key", m => m.TranslationKey),
        ["WithRetryAfter"] = key => key.WithRetryAfter(TimeSpan.FromSeconds(30)),
    };

    public static TheoryData<string, string> BuilderPairs()
    {
        var data = new TheoryData<string, string>();
        foreach (var added in NewBuilders.Keys)
        foreach (var other in OtherBuilders.Keys)
            data.Add(added, other);
        return data;
    }

    private static Dictionary<string, Func<ValidationKeyDefinition, ValidationKeyDefinition>> BuildOtherBuilders()
    {
        var builders = ParameterBuilders.ToDictionary(
            m => m.Name,
            m => (Func<ValidationKeyDefinition, ValidationKeyDefinition>)(key =>
                (ValidationKeyDefinition)m.Invoke(null, [key, "value", null])!));
        builders["WithFieldName"] = key => key.WithFieldName("id");
        builders["WithMetadata"] = key => key.WithMetadata("severity", "warning");
        builders["WithHttpStatusCode"] = key => key.WithHttpStatusCode(HttpStatusCode.TooManyRequests);
        builders["WithHttpStatusPriority"] = key => key.WithHttpStatusPriority(2);
        builders["WithSensitiveParameters"] = key => key.WithSensitiveParameters();
        builders["WithFieldParameter"] = key => key.WithStringParameter("path").WithFieldParameter("path");
        return builders;
    }

    // What a response for the key carries, with the metadata names, so both orders can be compared by value.
    private static string Describe(ValidationKeyDefinition key)
    {
        var message = ValidationMessage.CreateLenient(key);
        var headers = message.ResolveResponseHeaders().Select(h => $"{h.Key}={h.Value}");
        return $"{key.GetProblemCode()}|{string.Join(",", headers)}|{string.Join(",", key.Metadata.Keys.Order())}" +
               $"|{key.GetHttpStatusCode()}|{key.GetHttpStatusPriority()}|{key.FieldName}|{key.FieldParameter}|{key.Parameters.Count}";
    }

    [Theory]
    [MemberData(nameof(BuilderPairs))]
    public void NewMetadata_AndEveryOtherBuilder_KeepEachOther_InEitherOrder(string added, string other)
    {
        var addedFirst = OtherBuilders[other](NewBuilders[added](Limited));
        var addedLast = NewBuilders[added](OtherBuilders[other](Limited));

        Assert.Equal(Describe(addedLast), Describe(addedFirst));
        Assert.Equal(Describe(NewBuilders[added](Limited)).Split('|')[0], Describe(addedFirst).Split('|')[0]);
        Assert.Equal(Describe(NewBuilders[added](Limited)).Split('|')[1], Describe(addedFirst).Split('|')[1]);
    }

    [Fact]
    public void AllNewBuilders_SurviveEachOther()
    {
        var key = Limited.WithHttpStatusCode(HttpStatusCode.TooManyRequests).WithRetryAfter(TimeSpan.FromSeconds(30))
            .WithProblemCode("rate_limited").WithResponseHeader("X-Policy", "per-user").WithStringParameter("user");

        Assert.Equal(HttpStatusCode.TooManyRequests, key.GetHttpStatusCode());
        Assert.Equal(TimeSpan.FromSeconds(30), key.GetRetryAfter());
        Assert.Equal("rate_limited", key.GetProblemCode());
        Assert.Equal(["X-Policy=per-user", "Retry-After=30"],
            ValidationMessage.Create(key, "u1").ResolveResponseHeaders().Select(h => $"{h.Key}={h.Value}"));
    }

    [Fact]
    public void WithProblemCode_IsReadBack_OnTheKeyAndTheMessage()
    {
        var key = Limited.WithProblemCode("rate_limited");

        Assert.True(key.TryGetProblemCode(out var code));
        Assert.Equal("rate_limited", code);
        Assert.Equal("rate_limited", key.Metadata[ValidationKeyMetadata.ProblemCode]);
        Assert.Equal("rate_limited", ValidationMessage.Create(key).GetProblemCode());
        Assert.True(ValidationMessage.Create(key).TryGetProblemCode(out _));
        Assert.Null(Limited.GetProblemCode());
        Assert.False(Limited.TryGetProblemCode(out _));
    }

    [Fact]
    public void WithProblemCode_ReturnsACopy_AndReplacesAnEarlierCode()
    {
        var first = Limited.WithProblemCode("a");
        var second = first.WithProblemCode("b");

        Assert.Equal("a", first.GetProblemCode());
        Assert.Equal("b", second.GetProblemCode());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void WithProblemCode_RejectsAnEmptyCode(string? code)
        => Assert.Throws<ArgumentException>(() => Limited.WithProblemCode(code!));

    [Fact]
    public void Builders_RejectANullKey()
    {
        ValidationKeyDefinition key = null!;
        Assert.Throws<ArgumentNullException>(() => key.WithProblemCode("x"));
        Assert.Throws<ArgumentNullException>(() => key.WithResponseHeader("X-A", "1"));
        Assert.Throws<ArgumentNullException>(() => key.WithRetryAfter(TimeSpan.Zero));
    }

    [Fact]
    public void WithResponseHeader_AFixedAndAComputedValue_RenderPerMessage()
    {
        var key = ValidationKeyDefinition.Create("Api.QuotaExceeded").WithIntParameter("limit")
            .WithResponseHeader("X-Policy", "per-user")
            .WithResponseHeader("X-Limit", m => m.NamedParameters["limit"]!.ToString()!);

        var headers = ValidationMessage.Create(key, 100).ResolveResponseHeaders();

        Assert.Equal(["X-Policy=per-user", "X-Limit=100"], headers.Select(h => $"{h.Key}={h.Value}"));
        Assert.Equal("per-user", key.GetResponseHeaders()[0].ConstantValue);
        Assert.Null(key.GetResponseHeaders()[1].ConstantValue);
        Assert.Equal("X-Limit", key.GetResponseHeaders()[1].Name);
    }

    [Fact]
    public void WithResponseHeader_TheSameNameAgain_ReplacesInPlace_CaseInsensitively()
    {
        var key = Limited.WithResponseHeader("X-A", "1").WithResponseHeader("X-B", "2").WithResponseHeader("x-a", "3");

        Assert.Equal(["x-a=3", "X-B=2"],
            ValidationMessage.Create(key).ResolveResponseHeaders().Select(h => $"{h.Key}={h.Value}"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("X Policy")]
    [InlineData("X-Policy:")]
    [InlineData("Über")]
    public void WithResponseHeader_RejectsAnInvalidName(string? name)
    {
        Assert.Throws<ArgumentException>(() => Limited.WithResponseHeader(name!, "v"));
        Assert.Throws<ArgumentException>(() => Limited.WithResponseHeader(name!, _ => "v"));
    }

    [Theory]
    [InlineData("a\r\nSet-Cookie: x=1")]
    [InlineData("a\nb")]
    [InlineData("a\0")]
    public void WithResponseHeader_RejectsALineBreakInAFixedValue(string value)
        => Assert.Throws<ArgumentException>(() => Limited.WithResponseHeader("X-A", value));

    [Fact]
    public void WithResponseHeader_RejectsANullValue()
    {
        Assert.Throws<ArgumentNullException>(() => Limited.WithResponseHeader("X-A", (string)null!));
        Assert.Throws<ArgumentNullException>(() => Limited.WithResponseHeader("X-A", (Func<ValidationMessage, string>)null!));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("a\r\nb")]
    public void AComputedValue_ThatIsNullOrHasALineBreak_FailsWhenRendered(string? computed)
    {
        var message = ValidationMessage.Create(Limited.WithResponseHeader("X-A", _ => computed!));

        var error = Assert.Throws<InvalidOperationException>(() => message.ResolveResponseHeaders());
        Assert.Contains("X-A", error.Message);
    }

    [Fact]
    public void AKeyWithoutHeaders_ResolvesNone()
    {
        Assert.Empty(Limited.GetResponseHeaders());
        Assert.Empty(ValidationMessage.Create(Limited).ResolveResponseHeaders());
    }

    [Theory]
    [InlineData(30_000, "30")]
    [InlineData(1_200, "2")]
    [InlineData(1, "1")]
    [InlineData(0, "0")]
    [InlineData(90_000, "90")]
    public void WithRetryAfter_SendsDelaySeconds_RoundedUp(int milliseconds, string expected)
    {
        var key = Limited.WithRetryAfter(TimeSpan.FromMilliseconds(milliseconds));

        Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), key.GetRetryAfter());
        var header = Assert.Single(ValidationMessage.Create(key).ResolveResponseHeaders());
        Assert.Equal(new KeyValuePair<string, string>("Retry-After", expected), header);
    }

    [Fact]
    public void WithRetryAfter_TheLargestTimeSpan_DoesNotOverflow()
        => Assert.Equal("922337203686", ProblemMetadataExtensions.ToDelaySeconds(TimeSpan.MaxValue));

    [Fact]
    public void WithRetryAfter_RejectsANegativeDelay()
        => Assert.Throws<ArgumentOutOfRangeException>(() => Limited.WithRetryAfter(TimeSpan.FromSeconds(-1)));

    [Fact]
    public void WithRetryAfter_ReplacesADeclaredRetryAfterHeader_InEitherOrder()
    {
        var headerFirst = Limited.WithResponseHeader("retry-after", "999").WithRetryAfter(TimeSpan.FromSeconds(5));
        var headerLast = Limited.WithRetryAfter(TimeSpan.FromSeconds(5)).WithResponseHeader("Retry-After", "999");

        Assert.Equal(["Retry-After=5"], ValidationMessage.Create(headerFirst).ResolveResponseHeaders().Select(h => $"{h.Key}={h.Value}"));
        Assert.Equal(["Retry-After=5"], ValidationMessage.Create(headerLast).ResolveResponseHeaders().Select(h => $"{h.Key}={h.Value}"));
    }

    [Fact]
    public void SelectCandidate_ReturnsTheWinningMessage_AndTheFirstOnATie()
    {
        var notFound = ValidationMessage.Create(ValidationKeyDefinition.Create("A.NotFound").WithHttpStatusCode(HttpStatusCode.NotFound));
        var conflict = ValidationMessage.Create(ValidationKeyDefinition.Create("A.Conflict").WithHttpStatusCode(HttpStatusCode.Conflict));
        var conflictToo = ValidationMessage.Create(ValidationKeyDefinition.Create("B.Conflict").WithHttpStatusCode(HttpStatusCode.Conflict));

        Assert.Same(conflict, HttpStatusSelection.SelectCandidate([(notFound, 404), (conflict, 409), (conflictToo, 409)]).Message);
        Assert.Same(notFound, HttpStatusSelection.SelectCandidate([(notFound, 404), (conflict, 409)], m => m == notFound ? 1 : 0).Message);
        Assert.Equal(409, HttpStatusSelection.SelectCandidate([(notFound, 404), (conflict, 409)]).Status);
    }

    [Fact]
    public void ReadersOnAMessage_RejectANullMessage()
    {
        ValidationMessage message = null!;
        Assert.Throws<ArgumentNullException>(() => message.TryGetProblemCode(out _));
        Assert.Throws<ArgumentNullException>(() => message.ResolveResponseHeaders());
    }

    [Fact]
    public void ValidationKeyMetadata_NamesTheNewEntries()
    {
        var key = Limited.WithProblemCode("c").WithRetryAfter(TimeSpan.FromSeconds(1)).WithResponseHeader("X-A", "1");

        Assert.Equal(
            [ValidationKeyMetadata.ResponseHeaders, ValidationKeyMetadata.RetryAfter, ValidationKeyMetadata.ProblemCode],
            key.Metadata.Keys.Order(StringComparer.Ordinal));
        Assert.IsAssignableFrom<IReadOnlyList<ResponseHeaderDeclaration>>(key.Metadata[ValidationKeyMetadata.ResponseHeaders]);
    }
}
