using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;
using Microsoft.Extensions.Logging;

namespace JV.ResultUtilities.AspNetCore;

// Inside JV.ResultUtilities.* the bare name resolves to the ValidationMessage *namespace*; an alias
// declared inside this namespace takes precedence and restores the type.
using ValidationMessage = JV.ResultUtilities.ValidationMessage.ValidationMessage;

/// <summary>
/// Configures how <see cref="ResultExceptionHandler"/> turns a <c>ResultException</c> into a ProblemDetails
/// response. All defaults produce the historical body (400, <c>detail</c> joined with "; ") plus the
/// structured <c>errors</c> and <c>validation</c> extensions. <see cref="MapException{TException}"/> and
/// <see cref="HandleUnexpectedExceptions"/> let the handler answer other exceptions too; by default it leaves
/// them to the framework.
/// </summary>
public sealed class ResultProblemDetailsOptions
{
    private readonly Dictionary<string, int> _statusByKey = new(StringComparer.Ordinal);
    private readonly List<string> _precedence = [];
    private readonly Dictionary<Type, int> _statusByException = [];

    /// <summary>Status for a message whose key declares none. Default 400.</summary>
    public int DefaultStatusCode { get; set; } = 400;

    /// <summary>
    /// Emit <c>errors</c>: a field-name → messages dictionary in the same shape ASP.NET Core's own
    /// <c>ValidationProblemDetails</c> uses, so a client handles model-binding failures and domain
    /// failures with one code path. Each message goes under its <c>ValidationMessage.Field</c> (its
    /// <c>AtField</c> field, else its key's field parameter value, else its key's <c>FieldName</c>), rendered by
    /// <see cref="FieldFormat"/>; a message with none goes under <see cref="UnnamedFieldKey"/>. Default true.
    /// </summary>
    public bool IncludeErrorsExtension { get; set; } = true;

    /// <summary>
    /// Emit <c>validation</c>: one <see cref="ValidationProblemEntry"/> per message, with the stable key,
    /// field, translated message and named raw parameters. This is the lossless form, except that a parameter
    /// the key marks sensitive carries <c>"***"</c> instead of its value. Default true.
    /// </summary>
    public bool IncludeValidationExtension { get; set; } = true;

    /// <summary>Key used in <c>errors</c> for messages without a field name. Default "" (ASP.NET's convention).</summary>
    public string UnnamedFieldKey { get; set; } = string.Empty;

    /// <summary>
    /// How a message's field appears in the <c>errors</c> keys and in <c>validation[].field</c>:
    /// <see cref="ResultFieldFormat.Name"/>, as the message carries it, or <see cref="ResultFieldFormat.JsonPointer"/>,
    /// as an RFC 6901 pointer (<c>tags[2]</c> → <c>/tags/2</c>). A field parameter the key marks sensitive shows
    /// as <c>"***"</c> in either format. Default <see cref="ResultFieldFormat.Name"/>, the 11.0.0 body.
    /// </summary>
    public ResultFieldFormat FieldFormat { get; set; } = ResultFieldFormat.Name;

    /// <summary>
    /// The field the problem body shows for <paramref name="message"/>: its <c>RedactedField</c> in
    /// <see cref="FieldFormat"/>, or null when the message names no field. Exposed for tests and custom handlers.
    /// </summary>
    public string? RenderField(ValidationMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var field = message.RedactedField;
        if (field == null)
            return null;

        return FieldFormat switch
        {
            ResultFieldFormat.Name => field,
            // "***" stands for a redacted value, not for a path, so it is not turned into "/***".
            ResultFieldFormat.JsonPointer when field == ValidationParameter.RedactedValue && field != message.Field => field,
            ResultFieldFormat.JsonPointer => FieldPath.ToJsonPointer(field),
            _ => throw new ArgumentOutOfRangeException(nameof(FieldFormat), FieldFormat, "Unknown ResultFieldFormat."),
        };
    }

    /// <summary>Separator between translated messages in <c>detail</c>. Default "; ".</summary>
    public string MessageSeparator { get; set; } = "; ";

    /// <summary>
    /// Level at which a handled <c>ResultException</c> is logged. A validation failure is a client
    /// error, not a server fault; default <see cref="LogLevel.Information"/>. A mapped or unexpected exception
    /// answered with a status below 500 logs at this level too.
    /// </summary>
    public LogLevel ValidationFailureLogLevel { get; set; } = LogLevel.Information;

    /// <summary>
    /// Form of the <c>traceId</c> member: <see cref="ResultTraceIdFormat.TraceId"/>, the 32-hex W3C trace id
    /// that logs and trace backends index on, or <see cref="ResultTraceIdFormat.TraceParent"/>, the full
    /// <c>traceparent</c> ASP.NET Core's own problem bodies carry. Without a current <c>Activity</c> both
    /// use the request id. Applies to the bodies this package produces only; the framework's own 500 keeps
    /// its <c>traceparent</c>. Default <see cref="ResultTraceIdFormat.TraceId"/>.
    /// </summary>
    public ResultTraceIdFormat TraceIdFormat { get; set; } = ResultTraceIdFormat.TraceId;

    /// <summary>
    /// Response header that carries the same value as <c>traceId</c>, e.g. <c>"X-Trace-Id"</c>, on every
    /// response <see cref="ResultExceptionHandler"/>, <c>WithResultValidation()</c> and
    /// <c>ToProblemResult()</c> answer, including one with no body. Set it here rather than in a middleware: <c>UseExceptionHandler</c> clears the response
    /// headers before the handler runs. Default <c>null</c>, no header.
    /// </summary>
    public string? TraceIdResponseHeader { get; set; }

    /// <summary>
    /// Picks the response status from the per-message statuses (one per message, each resolved by
    /// <see cref="ResolveStatus"/>). It sees the statuses only; to see each message's key, set
    /// <see cref="MessageStatusSelector"/>, which wins when both are set. Without either,
    /// <see cref="SelectStatus(IReadOnlyList{ValidationMessage})"/> applies the default rule: the key listed
    /// first in <see cref="StatusPrecedence"/>, then the highest <c>WithHttpStatusPriority</c>, then the
    /// highest status.
    /// </summary>
    public Func<IReadOnlyList<int>, int>? StatusSelector { get; set; }

    /// <summary>
    /// Picks the response status from each message paired with the status <see cref="ResolveStatus"/>
    /// gives it, in the failure's order, so the selector can branch on <c>Message.KeyDefinition</c>. Wins
    /// over <see cref="StatusSelector"/> when both are set. Call <see cref="HttpStatusSelection.SelectStatus(IReadOnlyList{ValueTuple{ValidationMessage, int}})"/>
    /// to fall back to the default rule for the cases you do not handle.
    /// </summary>
    public Func<IReadOnlyList<(ValidationMessage Message, int Status)>, int>? MessageStatusSelector { get; set; }

    /// <summary>
    /// Maps a key to a status without touching the key's declaration — for keys you do not own, or
    /// when the domain must stay free of HTTP numbers. A status declared on the key itself
    /// (<c>WithHttpStatusCode</c> / <c>WithHttpStatus</c>) wins over this map.
    /// </summary>
    public ResultProblemDetailsOptions MapStatus(ValidationKeyDefinition key, int statusCode)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        _statusByKey[key.Key] = statusCode;
        return this;
    }

    /// <summary>
    /// Ranks <paramref name="keys"/> above every other key when a failure carries several statuses: the
    /// first listed key that the failure carries decides the status, whatever the keys' own
    /// <c>WithHttpStatusPriority</c> says. Use it for keys you do not own, as <see cref="MapStatus"/> is for
    /// their status. Keys you do not list keep their own priority, below every listed key. Calling it again
    /// appends after the keys already listed; a key already listed keeps its place.
    /// </summary>
    public ResultProblemDetailsOptions StatusPrecedence(params ValidationKeyDefinition[] keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        foreach (var key in keys)
        {
            ArgumentNullException.ThrowIfNull(key, nameof(keys));
            if (!_precedence.Contains(key.Key, StringComparer.Ordinal))
                _precedence.Add(key.Key);
        }

        return this;
    }

    /// <summary>Resolves the status for one message. Exposed for tests and custom handlers.</summary>
    public int ResolveStatus(ValidationMessage message)
    {
        if (message.TryGetHttpStatusCode(out var declared))
            return (int)declared;

        return _statusByKey.TryGetValue(KeyOf(message), out var mapped) ? mapped : DefaultStatusCode;
    }

    /// <summary>
    /// Picks the response status for <paramref name="messages"/>, as the exception handler and every other
    /// path of this package do. Each message takes part with the status <see cref="ResolveStatus"/> gives
    /// it: its key's declared status, else <see cref="MapStatus"/>, else <see cref="DefaultStatusCode"/>.
    /// Then <see cref="MessageStatusSelector"/> decides when set, else <see cref="StatusSelector"/>, else the
    /// default rule: the key listed first in <see cref="StatusPrecedence"/>, then the highest
    /// <c>WithHttpStatusPriority</c> (0 when a key declares none), then the highest status. That is the rule
    /// <c>result.GetHttpStatusCode()</c> applies in the core library, implemented once in
    /// <see cref="HttpStatusSelection"/>. No messages answer <see cref="DefaultStatusCode"/>.
    /// </summary>
    public int SelectStatus(IReadOnlyList<ValidationMessage> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        if (messages.Count == 0) return DefaultStatusCode;

        var resolved = messages.Select(m => (Message: m, Status: ResolveStatus(m))).ToArray();
        if (MessageStatusSelector != null) return MessageStatusSelector(resolved);
        if (StatusSelector != null) return StatusSelector(resolved.Select(r => r.Status).ToArray());

        return HttpStatusSelection.SelectStatus(resolved, PrecedenceOf);
    }

    /// <summary>
    /// The message that decided <paramref name="statusCode"/> for <paramref name="messages"/>: the body's top-level
    /// <c>code</c> and the response headers (<c>WithResponseHeader</c>, <c>WithRetryAfter</c>) come from it. Among
    /// the messages whose <see cref="ResolveStatus"/> is <paramref name="statusCode"/>, the default rule's winner
    /// (<see cref="StatusPrecedence"/>, then <c>WithHttpStatusPriority</c>, then the first). With the default
    /// rule that is the message that selected the status; with a custom selector it is the best-ranked message
    /// that answers the chosen status. When none answers it (a status override such as
    /// <c>ResultProblem(failure, 422)</c>), the default rule's winner among all messages. Null for no messages.
    /// </summary>
    public ValidationMessage? SelectMessage(IReadOnlyList<ValidationMessage> messages, int statusCode)
    {
        ArgumentNullException.ThrowIfNull(messages);
        if (messages.Count == 0) return null;

        var resolved = messages.Select(m => (Message: m, Status: ResolveStatus(m))).ToArray();
        var answering = resolved.Where(r => r.Status == statusCode).ToArray();
        var pool = answering.Length > 0 ? answering : resolved;
        return HttpStatusSelection.SelectCandidate(pool, PrecedenceOf).Message;
    }

    /// <summary>
    /// Applies <see cref="StatusSelector"/> to bare statuses, or else picks the highest. Without the
    /// messages it cannot see <see cref="StatusPrecedence"/>, key priorities or
    /// <see cref="MessageStatusSelector"/>; the package itself calls
    /// <see cref="SelectStatus(IReadOnlyList{ValidationMessage})"/>. No statuses answer
    /// <see cref="DefaultStatusCode"/>.
    /// </summary>
    public int SelectStatus(IReadOnlyList<int> statuses)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        if (statuses.Count == 0) return DefaultStatusCode;
        if (StatusSelector != null) return StatusSelector(statuses);

        return statuses.Max();
    }

    /// <summary>
    /// Answer every exception that is not a <c>ResultException</c> and that no <see cref="MapException{TException}"/>
    /// lists, instead of returning <c>false</c> and leaving it to the framework's own 500. The answer has
    /// <see cref="UnexpectedExceptionStatus"/> (a <c>BadHttpRequestException</c> keeps its own status) and the
    /// generic body: <c>type</c>, <c>title</c>, <c>status</c>, <c>instance</c>, <c>traceId</c> and <c>requestId</c>, as a
    /// Result problem has them, and never <c>detail</c> or anything else taken from the exception. The exception is
    /// logged at <see cref="UnexpectedExceptionLogLevel"/> with the trace id and the <c>traceparent</c>, because
    /// <c>UseExceptionHandler</c> no longer logs an exception a handler answered, and every
    /// <see cref="IResultFailureObserver"/> sees it. A client that aborted the request is never answered: the middleware
    /// sets 499 before any handler runs. Default <c>false</c>, the 11.0.0 behaviour.
    /// </summary>
    public bool HandleUnexpectedExceptions { get; set; }

    /// <summary>Status for an exception <see cref="HandleUnexpectedExceptions"/> answers. Default 500.</summary>
    public int UnexpectedExceptionStatus { get; set; } = 500;

    /// <summary>
    /// Level at which an exception <see cref="HandleUnexpectedExceptions"/> or <see cref="MapException{TException}"/>
    /// answers with a status of 500 or above is logged, with the exception. Default <see cref="LogLevel.Error"/>.
    /// </summary>
    public LogLevel UnexpectedExceptionLogLevel { get; set; } = LogLevel.Error;

    /// <summary>
    /// Answers a thrown <typeparamref name="TException"/>, or an exception derived from it, with
    /// <paramref name="statusCode"/> and the generic body <see cref="HandleUnexpectedExceptions"/> describes, which never
    /// carries the exception message. It works whether or not <see cref="HandleUnexpectedExceptions"/> is on. When
    /// several mapped types match, the most derived one wins. A <c>ResultException</c> always answers with its keys'
    /// status, and a client abort is never answered, whatever is mapped. Mapping the same type again replaces its status.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="statusCode"/> is outside 100–999, which no response can carry.</exception>
    public ResultProblemDetailsOptions MapException<TException>(int statusCode)
        where TException : Exception
    {
        if (statusCode is < 100 or > 999)
            throw new ArgumentOutOfRangeException(nameof(statusCode), statusCode, "An HTTP status code is between 100 and 999.");

        _statusByException[typeof(TException)] = statusCode;
        return this;
    }

    /// <summary>
    /// The status <see cref="MapException{TException}"/> gives <paramref name="exception"/>: that of the most derived
    /// mapped type it is an instance of. <c>false</c> when no mapped type matches. Exposed for tests and custom handlers.
    /// </summary>
    public bool TryResolveExceptionStatus(Exception exception, out int statusCode)
    {
        ArgumentNullException.ThrowIfNull(exception);
        // Walking up from the runtime type meets the most derived mapped type first.
        for (var type = exception.GetType(); type != null; type = type.BaseType)
        {
            if (_statusByException.TryGetValue(type, out statusCode))
                return true;
        }

        statusCode = 0;
        return false;
    }

    // The first listed key ranks highest; an unlisted key ranks 0, below every listed one.
    private int PrecedenceOf(ValidationMessage message)
    {
        var index = _precedence.IndexOf(KeyOf(message));
        return index < 0 ? 0 : _precedence.Count - index;
    }

    private static string KeyOf(ValidationMessage message) => message.KeyDefinition?.Key ?? message.TranslationKey;
}
