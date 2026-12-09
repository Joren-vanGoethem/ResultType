using JV.ResultUtilities.Extensions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JV.ResultUtilities.AspNetCore;

// Inside JV.ResultUtilities.* the bare name resolves to the ValidationMessage *namespace*; an alias
// declared inside this namespace takes precedence and restores the type.
using ValidationMessage = JV.ResultUtilities.ValidationMessage.ValidationMessage;

/// <summary>
/// The package's <see cref="IResultProblemDetailsFactory"/>: builds the RFC 9457 problem body for failed
/// validation messages. The status comes from the failing keys, <c>detail</c> is the translated messages,
/// and the <c>errors</c> and <c>validation</c> extensions carry the structured form. <c>code</c> is the
/// <c>WithProblemCode</c> of the message that decided the status (<see cref="ResultProblemDetailsOptions.SelectMessage"/>),
/// and each <c>validation</c> entry carries its own key's code; both are left out when the key declares none.
/// <see cref="ResultExceptionHandler"/>,
/// <see cref="ResultEndpointConventionBuilderExtensions.WithResultValidation{TBuilder}"/>,
/// <see cref="ResultProblemHttpResult"/> and <see cref="ResultControllerExtensions.ResultProblem"/> all build
/// their body through <see cref="IResultProblemDetailsFactory"/>, so a thrown failure and a returned one carry
/// the same body for a client that accepts JSON. <c>AddResultProblemDetails</c> registers it as a singleton,
/// under its own type and under the interface. It logs under its own category;
/// <see cref="ResultExceptionHandler"/> keeps logging under the handler's.
/// </summary>
public sealed class ResultProblemDetailsFactory : IResultProblemDetailsFactory
{
    private static readonly Dictionary<int, string> StatusCodeTypeUris = new()
    {
        [400] = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
        [401] = "https://tools.ietf.org/html/rfc9110#section-15.5.2",
        [403] = "https://tools.ietf.org/html/rfc9110#section-15.5.4",
        [404] = "https://tools.ietf.org/html/rfc9110#section-15.5.5",
        [405] = "https://tools.ietf.org/html/rfc9110#section-15.5.6",
        [409] = "https://tools.ietf.org/html/rfc9110#section-15.5.10",
        [410] = "https://tools.ietf.org/html/rfc9110#section-15.5.11",
        [412] = "https://tools.ietf.org/html/rfc9110#section-15.5.13",
        [422] = "https://tools.ietf.org/html/rfc9110#section-15.5.21",
        [423] = "https://tools.ietf.org/html/rfc4918#section-11.3",
        [500] = "https://tools.ietf.org/html/rfc9110#section-15.6.1",
        [503] = "https://tools.ietf.org/html/rfc9110#section-15.6.4",
    };

    private readonly IResultMessageTranslator _translator;
    private readonly IOptions<ResultProblemDetailsOptions> _options;
    private readonly ILogger _logger;

    public ResultProblemDetailsFactory(
        IResultMessageTranslator translator,
        IOptions<ResultProblemDetailsOptions> options,
        ILogger<ResultProblemDetailsFactory> logger)
        : this(translator, options, (ILogger)logger)
    {
    }

    // Lets ResultExceptionHandler keep logging under its own category, as it did before the extraction.
    internal ResultProblemDetailsFactory(
        IResultMessageTranslator translator,
        IOptions<ResultProblemDetailsOptions> options,
        ILogger logger)
    {
        _translator = translator;
        _options = options;
        _logger = logger;
    }

    /// <summary>
    /// Builds the problem body for <paramref name="messages"/> without writing it, and logs the
    /// rejection at <see cref="ResultProblemDetailsOptions.ValidationFailureLogLevel"/>. <c>traceId</c>
    /// takes the form <see cref="ResultProblemDetailsOptions.TraceIdFormat"/> selects, and keeps it when
    /// the body goes through <see cref="IProblemDetailsService"/>: ASP.NET Core's default writer replaces
    /// <c>traceId</c> with the <c>traceparent</c>, and <c>AddResultProblemDetails</c> puts this value back
    /// before the host's <c>CustomizeProblemDetails</c> runs.
    /// </summary>
    public ProblemDetails Create(HttpContext httpContext, IReadOnlyList<ValidationMessage> messages)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(messages);

        return BuildProblem(httpContext, messages, statusOverride: null);
    }

    /// <summary>
    /// Builds the problem body for <paramref name="failure"/>, as
    /// <see cref="Create(HttpContext, IReadOnlyList{ValidationMessage})"/> does for its messages. A
    /// <paramref name="statusCode"/> replaces the status the keys select, and <c>type</c>, <c>title</c> and
    /// the log entry follow it.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="statusCode"/> is outside 100–999, which no response can carry.</exception>
    public ProblemDetails Create(HttpContext httpContext, ResultType failure, int? statusCode = null)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(failure);
        if (statusCode is < 100 or > 999)
            throw new ArgumentOutOfRangeException(nameof(statusCode), statusCode, "An HTTP status code is between 100 and 999.");

        return BuildProblem(httpContext, failure.ValidationMessages, statusCode);
    }

    private ProblemDetails BuildProblem(HttpContext httpContext, IReadOnlyList<ValidationMessage> messages, int? statusOverride)
    {
        var opts = _options.Value;
        var statusCode = statusOverride ?? opts.SelectStatus(messages);
        var translated = messages.Select(m => ResultMessageText.TranslateOrKey(_translator, m)).ToArray();

        var problem = CreateGenericProblem(httpContext, statusCode, opts);
        problem.Detail = string.Join(opts.MessageSeparator, translated);

        var code = opts.SelectMessage(messages, statusCode)?.GetProblemCode();
        if (code != null)
            problem.Extensions["code"] = code;

        if (opts.IncludeErrorsExtension)
            problem.Extensions["errors"] = BuildErrors(messages, translated, opts);

        if (opts.IncludeValidationExtension)
            problem.Extensions["validation"] = BuildValidation(messages, translated, opts);

        _logger.Log(opts.ValidationFailureLogLevel,
            "Request {Method} {Path} rejected with {StatusCode}: {ValidationKeys}",
            httpContext.Request.Method, httpContext.Request.Path, statusCode,
            messages.Select(m => m.TranslationKey).ToArray());

        return problem;
    }

    /// <summary>
    /// The members every problem body of this package has, and the whole body for an exception the handler answers
    /// without a Result failure: <c>type</c>, <c>title</c>, <c>status</c>, <c>instance</c>, <c>traceId</c> and
    /// <c>requestId</c>. Nothing in it comes from an exception.
    /// </summary>
    internal static ProblemDetails CreateGenericProblem(HttpContext httpContext, int statusCode, ResultProblemDetailsOptions opts)
    {
        var problem = new ProblemDetails
        {
            Status = statusCode,
            Type = StatusCodeTypeUris.GetValueOrDefault(statusCode, "about:blank"),
            Title = ReasonPhrases.GetReasonPhrase(statusCode),
            Instance = $"{httpContext.Request.Method} {httpContext.Request.Path}",
        };

        ResultProblemTraceId.Stamp(httpContext, problem, opts.TraceIdFormat);
        problem.Extensions["requestId"] = httpContext.TraceIdentifier;
        return problem;
    }

    private static Dictionary<string, string[]> BuildErrors(
        IReadOnlyList<ValidationMessage> messages, string[] translated, ResultProblemDetailsOptions opts)
    {
        var grouped = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        for (var i = 0; i < messages.Count; i++)
        {
            var field = opts.RenderField(messages[i]) ?? opts.UnnamedFieldKey;
            if (!grouped.TryGetValue(field, out var list))
                grouped[field] = list = [];
            list.Add(translated[i]);
        }

        return grouped.ToDictionary(g => g.Key, g => g.Value.ToArray(), StringComparer.Ordinal);
    }

    private static ValidationProblemEntry[] BuildValidation(
        IReadOnlyList<ValidationMessage> messages, string[] translated, ResultProblemDetailsOptions opts)
    {
        var entries = new ValidationProblemEntry[messages.Count];
        for (var i = 0; i < messages.Count; i++)
        {
            var m = messages[i];
            entries[i] = new ValidationProblemEntry(
                m.TranslationKey,
                opts.RenderField(m),
                translated[i],
                m.RedactedNamedParameters)
            {
                Code = m.GetProblemCode(),
            };
        }

        return entries;
    }
}
