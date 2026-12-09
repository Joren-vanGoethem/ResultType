namespace JV.ResultUtilities.AspNetCore;

/// <summary>
/// The problem <c>type</c> URI this package writes for each HTTP status. It covers every status ASP.NET Core's
/// own problem bodies type (<c>Results.Problem</c>, <c>ControllerBase.Problem</c>, <c>IProblemDetailsService</c>)
/// with the same URI, plus <c>423 Locked</c>. Use it to build a problem by hand that matches the package's:
/// <c>new ProblemDetails { Status = 404, Type = ResultProblemTypes.For(404) }</c>.
/// </summary>
public static class ResultProblemTypes
{
    /// <summary>The <c>type</c> of a status this table does not cover. RFC 9457 reads an absent <c>type</c> as this value.</summary>
    public const string AboutBlank = "about:blank";

    // The framework's ProblemDetailsDefaults table (.NET 11), then the statuses only this package types.
    private static readonly Dictionary<int, string> TypeUris = new()
    {
        [400] = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
        [401] = "https://tools.ietf.org/html/rfc9110#section-15.5.2",
        [403] = "https://tools.ietf.org/html/rfc9110#section-15.5.4",
        [404] = "https://tools.ietf.org/html/rfc9110#section-15.5.5",
        [405] = "https://tools.ietf.org/html/rfc9110#section-15.5.6",
        [406] = "https://tools.ietf.org/html/rfc9110#section-15.5.7",
        [407] = "https://tools.ietf.org/html/rfc9110#section-15.5.8",
        [408] = "https://tools.ietf.org/html/rfc9110#section-15.5.9",
        [409] = "https://tools.ietf.org/html/rfc9110#section-15.5.10",
        [410] = "https://tools.ietf.org/html/rfc9110#section-15.5.11",
        [411] = "https://tools.ietf.org/html/rfc9110#section-15.5.12",
        [412] = "https://tools.ietf.org/html/rfc9110#section-15.5.13",
        [413] = "https://tools.ietf.org/html/rfc9110#section-15.5.14",
        [414] = "https://tools.ietf.org/html/rfc9110#section-15.5.15",
        [415] = "https://tools.ietf.org/html/rfc9110#section-15.5.16",
        [416] = "https://tools.ietf.org/html/rfc9110#section-15.5.17",
        [417] = "https://tools.ietf.org/html/rfc9110#section-15.5.18",
        [421] = "https://tools.ietf.org/html/rfc9110#section-15.5.20",
        [422] = "https://tools.ietf.org/html/rfc4918#section-11.2",
        [426] = "https://tools.ietf.org/html/rfc9110#section-15.5.22",
        [500] = "https://tools.ietf.org/html/rfc9110#section-15.6.1",
        [501] = "https://tools.ietf.org/html/rfc9110#section-15.6.2",
        [502] = "https://tools.ietf.org/html/rfc9110#section-15.6.3",
        [503] = "https://tools.ietf.org/html/rfc9110#section-15.6.4",
        [504] = "https://tools.ietf.org/html/rfc9110#section-15.6.5",
        [505] = "https://tools.ietf.org/html/rfc9110#section-15.6.6",
        [423] = "https://tools.ietf.org/html/rfc4918#section-11.3",
    };

    /// <summary>
    /// The <c>type</c> URI for <paramref name="statusCode"/>, e.g. <c>https://tools.ietf.org/html/rfc9110#section-15.5.5</c>
    /// for 404, or <see cref="AboutBlank"/> for a status the table does not cover.
    /// </summary>
    public static string For(int statusCode) => TypeUris.GetValueOrDefault(statusCode, AboutBlank);
}
