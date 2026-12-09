using System.Net;
using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCoreTests;

/// <summary>
/// Pins issue #42 at the ASP.NET Core boundary: the handler picks the status with the core's rule (the
/// highest declared priority first, then the highest status), so for the same failure
/// <c>(int?)result.GetHttpStatusCode() ?? DefaultStatusCode</c> equals the response status. Each case runs
/// through a real TestHost request, thrown and returned. The options the core cannot see
/// (<c>MapStatus</c>, <c>StatusPrecedence</c>, <c>DefaultStatusCode</c>) are pinned separately.
/// </summary>
public class StatusPrecedenceTests
{
    private static readonly ValidationKeyDefinition NotFound = ValidationKeyDefinition
        .Create("Order.NotFound").WithHttpStatusCode(HttpStatusCode.NotFound);

    private static readonly ValidationKeyDefinition Shipped = ValidationKeyDefinition
        .Create("Order.Shipped").WithHttpStatusCode(HttpStatusCode.Conflict);

    private static readonly ValidationKeyDefinition Invalid = ValidationKeyDefinition
        .Create("Order.Invalid").WithHttpStatusCode(HttpStatusCode.UnprocessableEntity);

    private static readonly ValidationKeyDefinition PaymentDown = ValidationKeyDefinition
        .Create("Payment.Down").WithHttpStatusCode(HttpStatusCode.ServiceUnavailable);

    private static readonly ValidationKeyDefinition NameRequired = ValidationKeyDefinition.Create("Order.NameRequired");

    /// <summary>The documented cases: name → (keys, the status both the core and the handler answer).</summary>
    private static readonly Dictionary<string, (ValidationKeyDefinition[] Keys, int Expected)> AgreeingCases = new()
    {
        ["one 404"] = ([NotFound], 404),
        ["404 + 404"] = ([NotFound, NotFound], 404),
        ["404 + 409"] = ([NotFound, Shipped], 409),
        ["409 + 404"] = ([Shipped, NotFound], 409),
        ["404 priority 1 + 409"] = ([NotFound.WithHttpStatusPriority(1), Shipped], 404),
        ["409 + 404 priority 1"] = ([Shipped, NotFound.WithHttpStatusPriority(1)], 404),
        ["404 + 409 priority -1"] = ([NotFound, Shipped.WithHttpStatusPriority(-1)], 404),
        ["404 priority 1 + 503"] = ([NotFound.WithHttpStatusPriority(1), PaymentDown], 404),
        ["409 + 503"] = ([Shipped, PaymentDown], 503),
        ["422 priority 2 + 404 priority 1 + 409"] =
            ([Invalid.WithHttpStatusPriority(2), NotFound.WithHttpStatusPriority(1), Shipped], 422),
        ["404 + no status"] = ([NotFound, NameRequired], 404),
        ["no status + 409"] = ([NameRequired, Shipped], 409),
        ["no status only"] = ([NameRequired], 400),
        ["no status + no status"] = ([NameRequired, NameRequired.WithFieldName("name")], 400),
    };

    /// <summary>Cases where only the handler sees what decides: its options, or a message without a status.</summary>
    private static readonly Dictionary<string, ValidationKeyDefinition[]> HandlerOnlyKeys = new()
    {
        ["mapped no status + 404"] = [NameRequired, NotFound],
        ["404 + 409 + listed 404"] = [NotFound, Shipped],
        ["404 + no status, default 422"] = [NotFound, NameRequired],
        ["no status priority 1 + 404"] = [NameRequired.WithHttpStatusPriority(1), NotFound],
        ["404 priority -1 + no status"] = [NotFound.WithHttpStatusPriority(-1), NameRequired],
    };

    public static TheoryData<string> AgreeingCaseNames => new(AgreeingCases.Keys);

    public static TheoryData<string, int, int> HandlerOnlyCases => new()
    {
        // MapStatus gives the key without a status 423; the core does not see the map.
        { "mapped no status + 404", 423, 404 },
        // StatusPrecedence(NotFound) ranks the listed key first; the core does not see the list.
        { "404 + 409 + listed 404", 404, 409 },
        // The message without a status takes part at DefaultStatusCode, here above 404.
        { "404 + no status, default 422", 422, 404 },
        // A priority on a key without a status ranks that message, at DefaultStatusCode, first.
        { "no status priority 1 + 404", 400, 404 },
        // A negative priority yields to the message without a status, which answers DefaultStatusCode.
        { "404 priority -1 + no status", 400, 404 },
    };

    private static ValidationKeyDefinition[] KeysOf(string name)
        => AgreeingCases.TryGetValue(name, out var agreeing) ? agreeing.Keys : HandlerOnlyKeys[name];

    private static Result Failure(params ValidationKeyDefinition[] keys)
        => Result.Create(keys.Select(k => ValidationMessage.Create(k)).ToArray());

    private static Task<TestApp> StartAsync(Action<ResultProblemDetailsOptions>? configure = null) => TestApp.StartAsync(
        services => services.Configure<ResultProblemDetailsOptions>(o => configure?.Invoke(o)),
        web =>
        {
            web.MapGet("/thrown/{name}", (string name) =>
            {
                Failure(KeysOf(name)).ThrowIfFailure();
                return Results.Ok();
            });
            web.MapGet("/returned/{name}", (string name) => Failure(KeysOf(name)).ToProblemResult());
        });

    private static async Task<int> StatusAsync(TestApp app, string route, string name)
        => (int)(await app.Client.GetAsync($"/{route}/{Uri.EscapeDataString(name)}")).StatusCode;

    [Theory]
    [MemberData(nameof(AgreeingCaseNames))]
    public async Task CoreAndHandler_Agree_ForEveryDocumentedCase(string name)
    {
        var (keys, expected) = AgreeingCases[name];
        var options = new ResultProblemDetailsOptions();
        await using var app = await StartAsync();

        var core = (int?)Failure(keys).GetHttpStatusCode() ?? options.DefaultStatusCode;
        var thrown = await StatusAsync(app, "thrown", name);
        var returned = await StatusAsync(app, "returned", name);

        Assert.Equal(expected, core);
        Assert.Equal(expected, thrown);
        Assert.Equal(expected, returned);
    }

    [Fact]
    public async Task NoStatusOnly_TheCoreReportsNone_AndTheHandlerAnswersTheDefault()
    {
        await using var app = await StartAsync(o => o.DefaultStatusCode = 422);

        Assert.Null(Failure(NameRequired).GetHttpStatusCode());
        Assert.Equal(422, await StatusAsync(app, "thrown", "no status only"));
    }

    [Theory]
    [MemberData(nameof(HandlerOnlyCases))]
    public async Task OnlyTheHandler_SeesItsOptions_AndTheMessagesWithoutAStatus(string name, int handler, int core)
    {
        await using var app = await StartAsync(o =>
        {
            if (name.StartsWith("mapped", StringComparison.Ordinal)) o.MapStatus(NameRequired, 423);
            if (name.Contains("listed", StringComparison.Ordinal)) o.StatusPrecedence(NotFound);
            if (name.Contains("default 422", StringComparison.Ordinal)) o.DefaultStatusCode = 422;
        });

        Assert.Equal(core, (int?)Failure(KeysOf(name)).GetHttpStatusCode());
        Assert.Equal(handler, await StatusAsync(app, "thrown", name));
        Assert.Equal(handler, await StatusAsync(app, "returned", name));
    }

    [Fact]
    public void StatusPrecedence_TheFirstListedKeyWins_OverEveryKeyPriority()
    {
        var options = new ResultProblemDetailsOptions().StatusPrecedence(Shipped, NotFound);

        Assert.Equal(409, options.SelectStatus(Failure(NotFound, Shipped, PaymentDown.WithHttpStatusPriority(9)).ValidationMessages));
        Assert.Equal(404, options.SelectStatus(Failure(NotFound, PaymentDown.WithHttpStatusPriority(9)).ValidationMessages));
    }

    [Fact]
    public void StatusPrecedence_UnlistedKeys_KeepTheirPriority_BelowEveryListedKey()
    {
        var options = new ResultProblemDetailsOptions().StatusPrecedence(NotFound);

        Assert.Equal(404, options.SelectStatus(Failure(NotFound, Invalid.WithHttpStatusPriority(5)).ValidationMessages));
        Assert.Equal(422, options.SelectStatus(Failure(Invalid.WithHttpStatusPriority(5), PaymentDown).ValidationMessages));
        Assert.Equal(503, options.SelectStatus(Failure(Invalid, PaymentDown).ValidationMessages));
    }

    [Fact]
    public void StatusPrecedence_CalledAgain_Appends_AndAListedKeyKeepsItsPlace()
    {
        var options = new ResultProblemDetailsOptions().StatusPrecedence(NotFound).StatusPrecedence(Shipped, NotFound);

        Assert.Equal(404, options.SelectStatus(Failure(Shipped, NotFound).ValidationMessages));
        Assert.Equal(409, options.SelectStatus(Failure(Shipped, PaymentDown).ValidationMessages));
    }

    [Fact]
    public void StatusPrecedence_MatchesTheKeyName_SoAParameterisedCopyOfTheKeyCounts()
    {
        var options = new ResultProblemDetailsOptions().StatusPrecedence(NotFound);
        var withParameter = ValidationMessage.Create(NotFound.WithGuidParameter("id"), Guid.NewGuid());

        Assert.Equal(404, options.SelectStatus([withParameter, ValidationMessage.Create(Shipped)]));
    }

    [Fact]
    public void StatusPrecedence_RejectsNull()
    {
        var options = new ResultProblemDetailsOptions();

        Assert.Throws<ArgumentNullException>(() => options.StatusPrecedence(null!));
        Assert.Throws<ArgumentNullException>(() => options.StatusPrecedence(NotFound, null!));
    }

    [Fact]
    public async Task MessageStatusSelector_SeesEachMessagesKey_AndItsResolvedStatus()
    {
        IReadOnlyList<(ValidationMessage Message, int Status)>? seen = null;
        await using var app = await StartAsync(o =>
        {
            o.MapStatus(NameRequired, 423);
            o.MessageStatusSelector = messages =>
            {
                seen = messages;
                return messages.Any(m => m.Message.KeyDefinition.Key == Shipped.Key)
                    ? 418
                    : HttpStatusSelection.SelectStatus(messages);
            };
        });

        Assert.Equal(418, await StatusAsync(app, "thrown", "no status + 409"));
        Assert.Equal(
            new[] { ("Order.NameRequired", 423), ("Order.Shipped", 409) },
            seen!.Select(s => (s.Message.KeyDefinition.Key, s.Status)));
        Assert.Equal(404, await StatusAsync(app, "returned", "one 404"));
    }

    [Fact]
    public void MessageStatusSelector_WinsOverStatusSelector()
    {
        var options = new ResultProblemDetailsOptions
        {
            StatusSelector = _ => 422,
            MessageStatusSelector = _ => 418,
        };

        Assert.Equal(418, options.SelectStatus(Failure(NotFound).ValidationMessages));
    }

    [Fact]
    public void StatusSelector_StillWorks_AndSeesOneStatusPerMessage()
    {
        IReadOnlyList<int>? seen = null;
        var options = new ResultProblemDetailsOptions { StatusSelector = s => { seen = s; return 422; } };

        Assert.Equal(422, options.SelectStatus(Failure(NotFound, NameRequired).ValidationMessages));
        Assert.Equal(new[] { 404, 400 }, seen);
    }

    [Fact]
    public void SelectStatus_OverBareStatuses_PicksTheHighest_OrAppliesStatusSelector()
    {
        Assert.Equal(409, new ResultProblemDetailsOptions().SelectStatus(new[] { 404, 409, 400 }));
        Assert.Equal(400, new ResultProblemDetailsOptions().SelectStatus(Array.Empty<int>()));
        Assert.Equal(422, new ResultProblemDetailsOptions { StatusSelector = _ => 422 }.SelectStatus(new[] { 404 }));
    }

    [Fact]
    public void SelectStatus_OverNoMessages_AnswersTheDefault_AndRejectsNull()
    {
        var options = new ResultProblemDetailsOptions { DefaultStatusCode = 418 };

        Assert.Equal(418, options.SelectStatus(Array.Empty<ValidationMessage>()));
        Assert.Throws<ArgumentNullException>(() => options.SelectStatus((IReadOnlyList<ValidationMessage>)null!));
        Assert.Throws<ArgumentNullException>(() => options.SelectStatus((IReadOnlyList<int>)null!));
    }

    [Fact]
    public async Task AnExplicitStatusCode_StillWinsOverTheSelection()
    {
        await using var app = await TestApp.StartAsync(
            services => services.Configure<ResultProblemDetailsOptions>(o =>
            {
                o.StatusPrecedence(NotFound);
                o.MessageStatusSelector = _ => 418;
            }),
            web => web.MapGet("/override", (HttpContext context, IResultProblemDetailsFactory factory) =>
                TypedResults.Problem(factory.Create(context, Failure(NotFound, Shipped), statusCode: 410))));

        var response = await app.Client.GetAsync("/override");

        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
        Assert.Equal(410, (await TestApp.ReadProblemAsync(response)).GetProperty("status").GetInt32());
    }
}
