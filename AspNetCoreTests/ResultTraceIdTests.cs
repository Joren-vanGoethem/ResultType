using System.Diagnostics;
using System.Net;
using System.Text.Json;
using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.Exceptions;
using JV.ResultUtilities.ValidationMessage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AspNetCoreTests;

/// <summary>
/// An <see cref="ActivityListener"/> is process-wide, and whether ASP.NET Core starts a request
/// <see cref="Activity"/> depends on it, so these tests never run beside another class.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ActivityListenerCollection
{
    public const string Name = "Activity listener";
}

/// <summary>
/// Issue #38: the <c>traceId</c> of a problem body this package produces survives ASP.NET Core's default
/// problem-details writer, which replaces it with <see cref="Activity.Id"/>. Every test runs the real
/// <c>AddProblemDetails</c> + <c>UseExceptionHandler</c> pipeline, so that writer runs.
/// </summary>
[Collection(ActivityListenerCollection.Name)]
public sealed class ResultTraceIdTests
{
    private const string ThrowPath = "/throw";
    private const string ProblemResultPath = "/problem-result";
    private const string FaultPath = "/fault";

    private static readonly ValidationKeyDefinition NotFound = ValidationKeyDefinition
        .Create("Gadget.NotFound").WithHttpStatus(404);

    public static TheoryData<string> PackagePaths => [ThrowPath, ProblemResultPath];

    [Theory]
    [MemberData(nameof(PackagePaths))]
    public async Task DefaultFormat_WritesThe32HexTraceIdOfTheRequestActivity(string path)
    {
        using var listener = ListenToEverything();
        await using var host = await TraceHost.StartAsync();

        var (response, body) = await host.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var activity = Assert.IsType<Activity>(host.RequestActivity);
        Assert.Equal(activity.TraceId.ToHexString(), body.GetProperty("traceId").GetString());
        Assert.Matches("^[0-9a-f]{32}$", body.GetProperty("traceId").GetString());
    }

    [Theory]
    [MemberData(nameof(PackagePaths))]
    public async Task TraceParentFormat_WritesTheW3CTraceParent(string path)
    {
        using var listener = ListenToEverything();
        await using var host = await TraceHost.StartAsync(
            after: s => s.Configure<ResultProblemDetailsOptions>(o => o.TraceIdFormat = ResultTraceIdFormat.TraceParent));

        var (_, body) = await host.GetAsync(path);

        var activity = Assert.IsType<Activity>(host.RequestActivity);
        Assert.Equal(activity.Id, body.GetProperty("traceId").GetString());
        Assert.Matches("^00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}$", body.GetProperty("traceId").GetString());
    }

    [Theory]
    [MemberData(nameof(PackagePaths))]
    public async Task ResponseHeader_CarriesTheSameValueAsTheBody(string path)
    {
        using var listener = ListenToEverything();
        await using var host = await TraceHost.StartAsync(
            after: s => s.Configure<ResultProblemDetailsOptions>(o => o.TraceIdResponseHeader = "X-Trace-Id"));

        var (response, body) = await host.GetAsync(path);

        var activity = Assert.IsType<Activity>(host.RequestActivity);
        Assert.Equal(activity.TraceId.ToHexString(), Assert.Single(response.Headers.GetValues("X-Trace-Id")));
        Assert.Equal(body.GetProperty("traceId").GetString(), Assert.Single(response.Headers.GetValues("X-Trace-Id")));
    }

    [Fact]
    public async Task ResponseHeader_IsWrittenWhenNoWriterAcceptsTheRequest()
    {
        using var listener = ListenToEverything();
        await using var host = await TraceHost.StartAsync(
            after: s => s.Configure<ResultProblemDetailsOptions>(o => o.TraceIdResponseHeader = "X-Trace-Id"));

        var request = new HttpRequestMessage(HttpMethod.Get, ThrowPath);
        request.Headers.Accept.ParseAdd("text/html");
        var response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync());
        var activity = Assert.IsType<Activity>(host.RequestActivity);
        Assert.Equal(activity.TraceId.ToHexString(), Assert.Single(response.Headers.GetValues("X-Trace-Id")));
    }

    [Fact]
    public async Task ResponseHeader_IsNotWrittenByDefault()
    {
        using var listener = ListenToEverything();
        await using var host = await TraceHost.StartAsync();

        var (response, _) = await host.GetAsync(ThrowPath);

        Assert.DoesNotContain(response.Headers, h => h.Key.Contains("trace", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [MemberData(nameof(PackagePaths))]
    public async Task HostCustomizeProblemDetails_RegisteredBeforeTheBridge_StillRuns(string path)
    {
        using var listener = ListenToEverything();
        await using var host = await TraceHost.StartAsync(before: AddHostCallback);

        var (_, body) = await host.GetAsync(path);

        Assert.Equal("yes", body.GetProperty("hostRan").GetString());
        Assert.Equal(host.RequestActivity!.TraceId.ToHexString(), body.GetProperty("traceId").GetString());
    }

    [Theory]
    [MemberData(nameof(PackagePaths))]
    public async Task HostCustomizeProblemDetails_RegisteredAfterTheBridge_StillRuns(string path)
    {
        using var listener = ListenToEverything();
        await using var host = await TraceHost.StartAsync(after: AddHostCallback);

        var (_, body) = await host.GetAsync(path);

        Assert.Equal("yes", body.GetProperty("hostRan").GetString());
        Assert.Equal(host.RequestActivity!.TraceId.ToHexString(), body.GetProperty("traceId").GetString());
    }

    [Fact]
    public async Task HostCustomizeProblemDetails_RunsLast_AndCanSetTraceIdItself()
    {
        using var listener = ListenToEverything();
        await using var host = await TraceHost.StartAsync(after: s => s.AddProblemDetails(o =>
            o.CustomizeProblemDetails = c => c.ProblemDetails.Extensions["traceId"] = "host-value"));

        var (_, body) = await host.GetAsync(ThrowPath);

        Assert.Equal("host-value", body.GetProperty("traceId").GetString());
    }

    [Fact]
    public async Task FrameworkFault_KeepsTheFrameworkTraceParent()
    {
        using var listener = ListenToEverything();
        await using var host = await TraceHost.StartAsync();

        var (response, body) = await host.GetAsync(FaultPath);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(host.RequestActivity!.Id, body.GetProperty("traceId").GetString());
    }

    [Theory]
    [MemberData(nameof(PackagePaths))]
    public async Task WithoutAnActivity_FallsBackToTheRequestId(string path)
    {
        await using var host = await TraceHost.StartAsync(
            after: s => s.Configure<ResultProblemDetailsOptions>(o => o.TraceIdResponseHeader = "X-Trace-Id"));

        var (response, body) = await host.GetAsync(path);

        Assert.Null(host.RequestActivity);
        var requestId = body.GetProperty("requestId").GetString();
        Assert.False(string.IsNullOrEmpty(requestId));
        Assert.Equal(requestId, body.GetProperty("traceId").GetString());
        Assert.Equal(requestId, Assert.Single(response.Headers.GetValues("X-Trace-Id")));
    }

    [Fact]
    public async Task RegisteringTheBridgeTwice_KeepsTheTraceId_AndRunsTheHostCallbackOnce()
    {
        using var listener = ListenToEverything();
        var calls = 0;
        await using var host = await TraceHost.StartAsync(after: s =>
        {
            s.AddResultProblemDetails();
            s.AddProblemDetails(o => o.CustomizeProblemDetails = _ => calls++);
        });

        var (_, body) = await host.GetAsync(ThrowPath);

        Assert.Equal(1, calls);
        Assert.Equal(host.RequestActivity!.TraceId.ToHexString(), body.GetProperty("traceId").GetString());
    }

    private static void AddHostCallback(IServiceCollection services) => services.AddProblemDetails(o =>
        o.CustomizeProblemDetails = c => c.ProblemDetails.Extensions["hostRan"] = "yes");

    private static ActivityListener ListenToEverything()
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    /// <summary>
    /// A host with no logging provider, so ASP.NET Core starts a request <see cref="Activity"/> only when an
    /// <see cref="ActivityListener"/> asks for one. <paramref name="before"/> runs before
    /// <c>AddResultProblemDetails</c>, <paramref name="after"/> after it.
    /// </summary>
    private sealed class TraceHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private TraceHost(WebApplication app)
        {
            _app = app;
        }

        // TestServer hands out a client only once the app has started.
        public HttpClient Client { get; private set; } = null!;

        /// <summary><see cref="Activity.Current"/> as the last endpoint saw it.</summary>
        public Activity? RequestActivity { get; private set; }

        public static async Task<TraceHost> StartAsync(
            Action<IServiceCollection>? before = null, Action<IServiceCollection>? after = null)
        {
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();
            builder.Services.AddProblemDetails();
            before?.Invoke(builder.Services);
            builder.Services.AddResultProblemDetails();
            after?.Invoke(builder.Services);

            var app = builder.Build();
            var host = new TraceHost(app);
            app.UseExceptionHandler();
            app.MapGet(ThrowPath, () =>
            {
                host.RequestActivity = Activity.Current;
                throw new ResultException(Result.Error(NotFound));
            });
            app.MapGet(ProblemResultPath, () =>
            {
                host.RequestActivity = Activity.Current;
                return Result.Error(NotFound).ToProblemResult();
            });
            app.MapGet(FaultPath, () =>
            {
                host.RequestActivity = Activity.Current;
                throw new InvalidOperationException("boom");
            });
            await app.StartAsync();
            host.Client = app.GetTestClient();
            return host;
        }

        public async Task<(HttpResponseMessage Response, JsonElement Body)> GetAsync(string path)
        {
            var response = await Client.GetAsync(path);
            var body = await TestApp.ReadProblemAsync(response);
            return (response, body);
        }

        public ValueTask DisposeAsync() => _app.DisposeAsync();
    }
}
