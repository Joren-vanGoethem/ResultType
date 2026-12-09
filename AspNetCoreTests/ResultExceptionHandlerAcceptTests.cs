using System.Collections.Concurrent;
using System.Net;
using System.Text;
using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.Exceptions;
using JV.ResultUtilities.ValidationMessage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AspNetCoreTests;

/// <summary>Records the level, category and exception of every log entry.</summary>
internal sealed class LevelRecordingLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<(LogLevel Level, string Category, string Message, Exception? Exception)> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => new LevelLogger(categoryName, Entries);

    public void Dispose()
    {
    }

    private sealed class LevelLogger(string category, ConcurrentQueue<(LogLevel, string, string, Exception?)> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
            => entries.Enqueue((logLevel, category, formatter(state, exception), exception));
    }
}

/// <summary>Writes the problem as plain text for <c>text/html</c> clients, the way an app opts into a body.</summary>
internal sealed class HtmlProblemDetailsWriter : IProblemDetailsWriter
{
    public bool CanWrite(ProblemDetailsContext context)
        => context.HttpContext.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.Ordinal);

    public ValueTask WriteAsync(ProblemDetailsContext context)
    {
        var response = context.HttpContext.Response;
        response.ContentType = "text/html";
        return new ValueTask(response.WriteAsync($"<h1>{context.ProblemDetails.Title}</h1>", Encoding.UTF8));
    }
}

/// <summary>
/// Issue #39: a thrown <see cref="ResultException"/> must answer with the key's status and no Error log,
/// whether or not a problem-details writer accepts the request's <c>Accept</c> header.
/// </summary>
public class ResultExceptionHandlerAcceptTests
{
    private const string MiddlewareCategory = "Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware";

    private static readonly ValidationKeyDefinition NameRequired = ValidationKeyDefinition.Create("Gadget.NameRequired");

    private static readonly ValidationKeyDefinition NotFound = ValidationKeyDefinition
        .Create("Gadget.NotFound").WithHttpStatus(404);

    private static async Task<(TestApp App, LevelRecordingLoggerProvider Logs)> StartAsync(
        Action<IServiceCollection>? services = null)
    {
        var logs = new LevelRecordingLoggerProvider();
        var app = await TestApp.StartAsync(
            s =>
            {
                s.AddSingleton<ILoggerProvider>(logs);
                services?.Invoke(s);
            },
            a =>
            {
                a.MapGet("/bad-request", () => { throw new ResultException(Result.Error(NameRequired)); });
                a.MapGet("/not-found", () => { throw new ResultException(Result.Error(NotFound)); });
            });
        return (app, logs);
    }

    private static Task<HttpResponseMessage> GetAsync(TestApp app, string path, string accept)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Accept.ParseAdd(accept);
        return app.Client.SendAsync(request);
    }

    private static void AssertNoMiddlewareError(LevelRecordingLoggerProvider logs)
        => Assert.DoesNotContain(logs.Entries, e => e.Category == MiddlewareCategory && e.Level >= LogLevel.Error);

    [Theory]
    [InlineData("/bad-request", HttpStatusCode.BadRequest)]
    [InlineData("/not-found", HttpStatusCode.NotFound)]
    public async Task AcceptHtml_AnswersTheKeyStatusWithAnEmptyBody_AndLogsNoError(string path, HttpStatusCode status)
    {
        var (app, logs) = await StartAsync();
        await using var _ = app;

        var response = await GetAsync(app, path, "text/html");

        Assert.Equal(status, response.StatusCode);
        Assert.Null(response.Content.Headers.ContentType);
        Assert.Empty(await response.Content.ReadAsStringAsync());
        AssertNoMiddlewareError(logs);
    }

    [Theory]
    [InlineData("/bad-request", HttpStatusCode.BadRequest)]
    [InlineData("/not-found", HttpStatusCode.NotFound)]
    public async Task AcceptJson_AnswersTheKeyStatusWithTheProblemBody_AndLogsNoError(string path, HttpStatusCode status)
    {
        var (app, logs) = await StartAsync();
        await using var _ = app;

        var response = await GetAsync(app, path, "application/json");

        Assert.Equal(status, response.StatusCode);
        var problem = await TestApp.ReadProblemAsync(response);
        Assert.Equal((int)status, problem.GetProperty("status").GetInt32());
        AssertNoMiddlewareError(logs);
    }

    [Fact]
    public async Task AcceptHtml_UsesAWriterTheAppRegistersForIt()
    {
        var (app, logs) = await StartAsync(s => s.AddSingleton<IProblemDetailsWriter, HtmlProblemDetailsWriter>());
        await using var _ = app;

        var response = await GetAsync(app, "/not-found", "text/html");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("<h1>Not Found</h1>", await response.Content.ReadAsStringAsync());
        AssertNoMiddlewareError(logs);
    }
}
