using System.Diagnostics;

namespace JV.ResultUtilities.AspNetCore;

/// <summary>
/// Which form of the current trace <see cref="ResultProblemDetailsOptions.TraceIdFormat"/> puts in the
/// <c>traceId</c> member of a problem body this package produces. Without a current <see cref="Activity"/>
/// both forms fall back to <see cref="Microsoft.AspNetCore.Http.HttpContext.TraceIdentifier"/>.
/// </summary>
public enum ResultTraceIdFormat
{
    /// <summary>
    /// The 32-hex W3C trace id (<see cref="Activity.TraceId"/>), e.g. <c>4bf92f3577b34da6a3ce929d0e0e4736</c>:
    /// the value log correlation and trace backends index on. An <see cref="Activity"/> that does not use
    /// the W3C id format has no trace id, so the request id is used instead.
    /// </summary>
    TraceId,

    /// <summary>
    /// The full W3C <c>traceparent</c> (<see cref="Activity.Id"/>), e.g.
    /// <c>00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01</c>: what ASP.NET Core's own problem
    /// bodies carry.
    /// </summary>
    TraceParent,
}
