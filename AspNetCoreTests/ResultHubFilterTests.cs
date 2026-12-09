using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AspNetCoreTests;

public sealed class GadgetHub : Hub
{
    public static readonly ValidationKeyDefinition Locked = ValidationKeyDefinition
        .Create("Gadget.Locked").WithStringParameter("Owner");

    public string Find(Guid id)
    {
        Result.Error(GadgetKeys.NotFound, id).ThrowIfFailure();
        return "found";
    }

    public void Both(Guid id) =>
        Result.Error(GadgetKeys.NotFound, id).Merge(Result.Error(Locked, "alice")).ThrowIfFailure();

    public void Fault() => throw new InvalidOperationException("secret connection string");
}

/// <summary>A real hub over TestHost, reached by the SignalR .NET client over long polling.</summary>
internal sealed class HubHost : IAsyncDisposable
{
    private readonly WebApplication _app;

    private HubHost(WebApplication app, HubConnection connection)
    {
        _app = app;
        Connection = connection;
    }

    public HubConnection Connection { get; }

    public IServiceProvider Services => _app.Services;

    public static async Task<HubHost> StartAsync(Action<IServiceCollection> services)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        services(builder.Services);

        var app = builder.Build();
        app.MapHub<GadgetHub>("/gadgets");
        await app.StartAsync();

        var server = app.GetTestServer();
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, "gadgets"), o =>
            {
                o.Transports = HttpTransportType.LongPolling;
                o.HttpMessageHandlerFactory = _ => server.CreateHandler();
            })
            .Build();
        await connection.StartAsync();
        return new HubHost(app, connection);
    }

    public async Task<string> ErrorOfAsync(string method, params object?[] args)
    {
        var error = await Assert.ThrowsAsync<HubException>(() => Connection.InvokeCoreAsync(method, args));
        return error.Message;
    }

    public async ValueTask DisposeAsync()
    {
        await Connection.DisposeAsync();
        await _app.DisposeAsync();
    }
}

/// <summary>Issue #41: a hub method throwing a <c>ResultException</c> reaches the client as a <c>HubException</c>.</summary>
public class ResultHubFilterTests
{
    private const string Prefix = "An unexpected error occurred invoking '{0}' on the server.";
    private static readonly Guid Id = Guid.Parse("3f2c0000-0000-0000-0000-000000000041");

    private static Task<HubHost> StartAsync(Action<ResultHubFilterOptions>? configure = null) => HubHost.StartAsync(s =>
    {
        s.AddResultProblemDetails<UpperCaseTranslator>();
        s.AddSignalR().AddResultHubFilter(configure);
    });

    [Fact]
    public async Task ThrownResultException_ReachesTheClientWithTheTranslatedDetail()
    {
        await using var host = await StartAsync();

        var message = await host.ErrorOfAsync(nameof(GadgetHub.Find), Id);

        Assert.Equal($"{string.Format(Prefix, "Find")} HubException: GADGET.NOTFOUND:{Id}", message);
    }

    [Fact]
    public async Task SeveralMessages_AreJoinedWithTheProblemDetailSeparator()
    {
        await using var host = await StartAsync();

        var message = await host.ErrorOfAsync(nameof(GadgetHub.Both), Id);

        Assert.EndsWith($"HubException: GADGET.NOTFOUND:{Id}; GADGET.LOCKED:alice", message);
    }

    [Fact]
    public async Task KeyAndMessage_PrefixesEachKey()
    {
        await using var host = await StartAsync(o => o.ErrorFormat = ResultHubErrorFormat.KeyAndMessage);

        var message = await host.ErrorOfAsync(nameof(GadgetHub.Both), Id);

        Assert.EndsWith($"HubException: Gadget.NotFound: GADGET.NOTFOUND:{Id}; Gadget.Locked: GADGET.LOCKED:alice", message);
    }

    [Fact]
    public async Task KeyWithParametersAndMessage_AddsTheParameters()
    {
        await using var host = await StartAsync(o => o.ErrorFormat = ResultHubErrorFormat.KeyWithParametersAndMessage);

        var message = await host.ErrorOfAsync(nameof(GadgetHub.Both), Id);

        Assert.EndsWith($"HubException: Gadget.NotFound ({Id}): GADGET.NOTFOUND:{Id}; Gadget.Locked (alice): GADGET.LOCKED:alice", message);
    }

    [Fact]
    public async Task WithoutTranslations_TheDefaultCarriesTheKeyAndNoParameter()
    {
        await using var host = await HubHost.StartAsync(s => s.AddSignalR().AddResultHubFilter());

        var message = await host.ErrorOfAsync(nameof(GadgetHub.Both), Id);

        Assert.EndsWith("HubException: Gadget.NotFound; Gadget.Locked", message);
        Assert.DoesNotContain("alice", message);
    }

    [Fact]
    public async Task OtherExceptions_KeepSignalRsGenericMessage()
    {
        await using var host = await StartAsync();

        var message = await host.ErrorOfAsync(nameof(GadgetHub.Fault));

        Assert.Equal(string.Format(Prefix, "Fault"), message);
    }

    [Fact]
    public async Task WithoutTheFilter_TheClientGetsTheGenericMessage()
    {
        await using var host = await HubHost.StartAsync(s => s.AddSignalR());

        var message = await host.ErrorOfAsync(nameof(GadgetHub.Find), Id);

        Assert.Equal(string.Format(Prefix, "Find"), message);
    }

    [Fact]
    public async Task AddResultHubFilter_Twice_InstallsTheFilterOnce_AndAppliesBothConfigurations()
    {
        await using var host = await HubHost.StartAsync(s => s.AddSignalR()
            .AddResultHubFilter(o => o.ErrorFormat = ResultHubErrorFormat.KeyAndMessage)
            .AddResultHubFilter(o => o.ErrorFormat = ResultHubErrorFormat.KeyWithParametersAndMessage));

        var message = await host.ErrorOfAsync(nameof(GadgetHub.Find), Id);

        Assert.Single(host.Services.GetServices<ResultHubFilter>());
        Assert.EndsWith($"HubException: Gadget.NotFound ({Id})", message);
    }
}
