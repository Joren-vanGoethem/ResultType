using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.Exceptions;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AspNetCoreTests;

/// <summary>A translator whose template, chosen by the key's author, shows the URL.</summary>
internal sealed class FeedTemplateTranslator : IResultMessageTranslator
{
    public string Translate(ValidationMessage message) =>
        message.Parameters.Length == 0 ? "" : $"Feed {message.Parameters[0]} could not be reached.";
}

/// <summary>Records every log entry's text together with the message of the exception it carries.</summary>
internal sealed class ExceptionRecordingLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<string> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName, Entries);

    public void Dispose()
    {
    }

    private sealed class Logger(string category, ConcurrentQueue<string> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
            => entries.Enqueue($"{category}: {formatter(state, exception)} {exception}");
    }
}

/// <summary>
/// Issue #45: a sensitive parameter never reaches the handler's log, the exception the middleware logs, the
/// <c>validation[].parameters</c> extension, <see cref="KeyWithParametersResultMessageTranslator"/> or the hub
/// filter's key part, while a real translator's <c>detail</c> still renders it.
/// </summary>
public class SensitiveParameterTests
{
    private const string Secret = "https://admin:s3cr3t@feeds.example.com/rss";
    private const string Password = "s3cr3t";

    private static readonly ValidationKeyDefinition Unreachable = ValidationKeyDefinition
        .Create("Feed.Unreachable")
        .WithUriParameter("url")
        .WithSensitiveParameter("url")
        .WithHttpStatusCode(HttpStatusCode.BadGateway);

    private static readonly ValidationKeyDefinition PlainUnreachable = ValidationKeyDefinition
        .Create("Feed.Unreachable")
        .WithUriParameter("url")
        .WithHttpStatusCode(HttpStatusCode.BadGateway);

    private static async Task<(JsonElement Body, ExceptionRecordingLoggerProvider Logs)> ThrowAsync(
        ValidationKeyDefinition key, Action<IServiceCollection>? services = null)
    {
        var logs = new ExceptionRecordingLoggerProvider();
        await using var app = await TestApp.StartAsync(
            s =>
            {
                s.AddSingleton<ILoggerProvider>(logs);
                s.Replace(ServiceDescriptor.Singleton<IResultMessageTranslator, FeedTemplateTranslator>());
                services?.Invoke(s);
            },
            a => a.MapGet("/feed", () => Result.Error(key, new Uri(Secret)).ThrowIfFailure()));

        var response = await app.Client.GetAsync("/feed");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        return (await TestApp.ReadProblemAsync(response), logs);
    }

    [Fact]
    public async Task ThroughTheHandler_TheValidationExtensionRedacts_AndDetailRendersTheValue()
    {
        var (body, _) = await ThrowAsync(Unreachable);

        var entry = body.GetProperty("validation")[0];
        Assert.Equal("***", entry.GetProperty("parameters").GetProperty("url").GetString());
        Assert.Equal($"Feed {Secret} could not be reached.", body.GetProperty("detail").GetString());
        Assert.Equal($"Feed {Secret} could not be reached.", entry.GetProperty("message").GetString());
    }

    [Fact]
    public async Task ThroughTheHandler_NoLogEntryCarriesTheValue()
    {
        var (_, logs) = await ThrowAsync(Unreachable);

        Assert.Contains(logs.Entries, e => e.Contains("rejected with 502: Feed.Unreachable", StringComparison.Ordinal));
        Assert.DoesNotContain(logs.Entries, e => e.Contains(Password, StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithMiddlewareDiagnosticsOn_TheLoggedExceptionIsRedacted()
    {
        var (_, logs) = await ThrowAsync(Unreachable,
            s => s.Configure<ExceptionHandlerOptions>(o => o.SuppressDiagnosticsCallback = _ => false));

        Assert.Contains(logs.Entries, e => e.Contains("ValidationKey: Feed.Unreachable Parameters: ***", StringComparison.Ordinal));
        Assert.DoesNotContain(logs.Entries, e => e.Contains(Password, StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnmarkedKey_EchoesTheValueAsBefore()
    {
        var (body, logs) = await ThrowAsync(PlainUnreachable);

        Assert.Equal(Secret, body.GetProperty("validation")[0].GetProperty("parameters").GetProperty("url").GetString());
        Assert.Contains(logs.Entries, e => e.Contains("Request GET /feed rejected with 502: Feed.Unreachable", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ToProblemResult_RedactsTheValidationExtensionToo()
    {
        await using var app = await TestApp.StartAsync(
            s => s.Replace(ServiceDescriptor.Singleton<IResultMessageTranslator, FeedTemplateTranslator>()),
            a => a.MapGet("/feed", () => Result.Error(Unreachable, new Uri(Secret)).ToProblemResult()));

        var body = await TestApp.ReadProblemAsync(await app.Client.GetAsync("/feed"));

        Assert.Equal("***", body.GetProperty("validation")[0].GetProperty("parameters").GetProperty("url").GetString());
        Assert.Equal($"Feed {Secret} could not be reached.", body.GetProperty("detail").GetString());
    }

    [Fact]
    public void KeyWithParametersTranslator_RedactsTheSensitiveValue()
    {
        var translator = new KeyWithParametersResultMessageTranslator();

        Assert.Equal("Feed.Unreachable (***)", translator.Translate(ValidationMessage.Create(Unreachable, new Uri(Secret))));
        Assert.Equal($"Feed.Unreachable ({Secret})", translator.Translate(ValidationMessage.Create(PlainUnreachable, new Uri(Secret))));
    }

    [Theory]
    [InlineData(ResultHubErrorFormat.Message, $"Feed {Secret} could not be reached.")]
    [InlineData(ResultHubErrorFormat.KeyAndMessage, $"Feed.Unreachable: Feed {Secret} could not be reached.")]
    [InlineData(ResultHubErrorFormat.KeyWithParametersAndMessage, $"Feed.Unreachable (***): Feed {Secret} could not be reached.")]
    public async Task HubFilter_RedactsTheKeyPart_AndKeepsTheTranslatedText(ResultHubErrorFormat format, string expected)
    {
        var filter = new ResultHubFilter(
            new FeedTemplateTranslator(),
            Options.Create(new ResultProblemDetailsOptions()),
            Options.Create(new ResultHubFilterOptions { ErrorFormat = format }));

        var error = await Assert.ThrowsAsync<HubException>(async () => await filter.InvokeMethodAsync(
            null!, _ => throw new ResultException(ValidationMessage.Create(Unreachable, new Uri(Secret)))));

        Assert.Equal(expected, error.Message);
    }
}
