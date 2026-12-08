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

/// <summary>An in-memory app with the package's real pipeline: ProblemDetails, the handler, UseExceptionHandler.</summary>
internal sealed class TestApp : IAsyncDisposable
{
    private readonly WebApplication _app;

    private TestApp(WebApplication app)
    {
        _app = app;
        Client = app.GetTestClient();
    }

    public HttpClient Client { get; }

    public int ExceptionHandlerInvocations =>
        _app.Services.GetServices<IExceptionHandler>().OfType<CountingExceptionHandler>().Single().Invocations;

    public IEnumerable<Endpoint> Endpoints =>
        ((IEndpointRouteBuilder)_app).DataSources.SelectMany(source => source.Endpoints);

    public static async Task<TestApp> StartAsync(Action<IServiceCollection> services, Action<WebApplication> map)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddExceptionHandler<CountingExceptionHandler>();
        builder.Services.AddResultProblemDetails();
        services(builder.Services);

        var app = builder.Build();
        app.UseExceptionHandler();
        map(app);
        await app.StartAsync();
        return new TestApp(app);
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
    /// <c>requestId</c>, after checking the members the issue names are there to compare.
    /// </summary>
    public static void AssertSameProblem(JsonElement expected, JsonElement actual)
    {
        foreach (var member in new[] { "status", "type", "title", "detail", "instance", "errors", "validation" })
            Assert.Equal(expected.GetProperty(member).GetRawText(), actual.GetProperty(member).GetRawText());

        Assert.Equal(Members(expected), Members(actual));
    }

    private static Dictionary<string, string> Members(JsonElement body) => body.EnumerateObject()
        .Where(p => p.Name is not ("traceId" or "requestId"))
        .ToDictionary(p => p.Name, p => p.Value.GetRawText());

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
