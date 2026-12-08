using System.Collections.Concurrent;
using System.Text.Json;
using JV.ResultUtilities.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AspNetCoreTests;

/// <summary>
/// Counts every exception the exception-handler middleware sees and leaves it to the next handler.
/// Registered ahead of <see cref="ResultExceptionHandler"/>, so a count of zero proves nothing was thrown.
/// </summary>
internal sealed class CountingExceptionHandler : IExceptionHandler
{
    public int Invocations { get; private set; }

    public ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        Invocations++;
        return ValueTask.FromResult(false);
    }
}

/// <summary>Records every log entry with its category, so a test can assert which class logged.</summary>
internal sealed class CategoryRecordingLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<(string Category, string Message)> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => new CategoryLogger(categoryName, Entries);

    public void Dispose()
    {
    }

    private sealed class CategoryLogger(string category, ConcurrentQueue<(string, string)> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
            => entries.Enqueue((category, formatter(state, exception)));
    }
}

/// <summary>
/// An in-memory app with the package's real pipeline: ProblemDetails, the handler, UseExceptionHandler.
/// Scopes are validated, so a scoped validator resolved from the root provider fails the test. Every
/// body carries <c>exceptionSeen</c>, set by <c>CustomizeProblemDetails</c> from
/// <see cref="ProblemDetailsContext.Exception"/>.
/// </summary>
internal sealed class TestApp : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly CategoryRecordingLoggerProvider _logs;

    private TestApp(WebApplication app, CategoryRecordingLoggerProvider logs)
    {
        _app = app;
        _logs = logs;
        Client = app.GetTestClient();
    }

    public HttpClient Client { get; }

    public IEnumerable<(string Category, string Message)> Logs => _logs.Entries;

    public int ExceptionHandlerInvocations =>
        _app.Services.GetServices<IExceptionHandler>().OfType<CountingExceptionHandler>().Single().Invocations;

    public IEnumerable<Endpoint> Endpoints =>
        ((IEndpointRouteBuilder)_app).DataSources.SelectMany(source => source.Endpoints);

    public Endpoint Endpoint(string pattern) =>
        Endpoints.OfType<RouteEndpoint>().Single(e => e.RoutePattern.RawText == pattern);

    public static async Task<TestApp> StartAsync(Action<IServiceCollection> services, Action<WebApplication> map)
    {
        var logs = new CategoryRecordingLoggerProvider();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.WebHost.UseDefaultServiceProvider(o => { o.ValidateScopes = true; o.ValidateOnBuild = true; });
        builder.Logging.ClearProviders().AddProvider(logs);
        builder.Services.AddExceptionHandler<CountingExceptionHandler>();
        builder.Services.AddResultProblemDetails();
        builder.Services.Configure<ProblemDetailsOptions>(o =>
            o.CustomizeProblemDetails = context => context.ProblemDetails.Extensions["exceptionSeen"] = context.Exception is not null);
        services(builder.Services);

        var app = builder.Build();
        app.UseExceptionHandler();
        map(app);
        await app.StartAsync();
        return new TestApp(app, logs);
    }

    public static Task<TestApp> StartMvcAsync(Action<IServiceCollection> services) => StartAsync(
        s =>
        {
            s.AddControllers().AddApplicationPart(typeof(TestApp).Assembly);
            services(s);
        },
        app => app.MapControllers());

    public static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    /// <summary>
    /// Compares two problem bodies member by member, ignoring the per-request <c>traceId</c> and
    /// <c>requestId</c> and the <c>exceptionSeen</c> probe (true only on the thrown path, asserted
    /// separately), after checking the members the issue names are there to compare.
    /// </summary>
    public static void AssertSameProblem(JsonElement expected, JsonElement actual)
    {
        foreach (var member in new[] { "status", "type", "title", "detail", "instance", "errors", "validation" })
            Assert.Equal(expected.GetProperty(member).GetRawText(), actual.GetProperty(member).GetRawText());

        Assert.Equal(Members(expected), Members(actual));
    }

    private static Dictionary<string, string> Members(JsonElement body) => body.EnumerateObject()
        .Where(p => p.Name is not ("traceId" or "requestId" or "exceptionSeen"))
        .ToDictionary(p => p.Name, p => p.Value.GetRawText());

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
