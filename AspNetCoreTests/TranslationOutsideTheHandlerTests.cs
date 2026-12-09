using System.Globalization;
using System.Net;
using System.Text.Json;
using AspNetCoreTests.Localization;
using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace AspNetCoreTests;

/// <summary>A plain translator that answers with the key itself, as a resource lookup that found nothing does.</summary>
internal sealed class EchoKeyTranslator : IResultMessageTranslator
{
    public string Translate(ValidationMessage message) => message.TranslationKey;
}

/// <summary>
/// <c>TryTranslate</c>, <c>Translate(key, …)</c> and <c>Describe</c> for code outside the handler, the README
/// registration of <see cref="StringLocalizerResultMessageTranslator{TResource}"/>, and why
/// <c>UseRequestLocalization</c> must come before <c>UseExceptionHandler</c>.
/// </summary>
public class TranslationOutsideTheHandlerTests
{
    private static readonly ValidationKeyDefinition Locked = ValidationKeyDefinition.Create("Legacy.Locked");

    /// <summary>The order total key with its <c>total</c> marked sensitive.</summary>
    private static readonly ValidationKeyDefinition SensitiveTotal = TranslatorKeys.Total.WithSensitiveParameter("total");

    /// <summary>
    /// A found message with a problem code and a per-message field, one with a sensitive parameter, one only in
    /// English, and one with no resource at all.
    /// </summary>
    private static Result Failure() => Result.Error(
    [
        ValidationMessage.Create(TranslatorKeys.Missing.WithProblemCode("order-missing"), "A-1").AtField("lines[0].orderId"),
        ValidationMessage.Create(SensitiveTotal, 1.5m, 2m),
        ValidationMessage.Create(TranslatorKeys.OnlyEnglish),
        ValidationMessage.Create(TranslatorKeys.Unknown),
    ]);

    private static void UseShippedTranslator(IServiceCollection services)
    {
        services.AddLocalization();
        services.AddResultProblemDetails<StringLocalizerResultMessageTranslator<TranslatorMessages>>();
        services.Configure<StringLocalizerResultMessageTranslatorOptions>(o => o.DefaultCulture = new CultureInfo("en"));
    }

    /// <summary>
    /// An in-memory app whose middleware order the caller sets, with <c>/fail</c> throwing <see cref="Failure"/>,
    /// <c>/describe</c> answering <c>Describe(Failure())</c> as text, <c>/locked</c> throwing
    /// <see cref="Locked"/> and <c>/locked-returned</c> returning it with <c>ToProblemResult()</c>. The request runs in the test's execution context, so the culture outside request
    /// localization is the one the test sets, not the machine's.
    /// </summary>
    private static async Task<WebApplication> StartAsync(Action<IServiceCollection> services, Action<WebApplication> pipeline)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer(o => o.PreserveExecutionContext = true);
        builder.Logging.ClearProviders();
        services(builder.Services);

        var app = builder.Build();
        pipeline(app);
        app.MapGet("/fail", IResult () =>
        {
            Failure().ThrowIfFailure();
            return Results.Ok();
        });
        app.MapGet("/describe", (IResultMessageTranslator translator) => translator.Describe(Failure()));
        app.MapGet("/locked", IResult () =>
        {
            Result.Error(Locked).ThrowIfFailure();
            return Results.Ok();
        });
        app.MapGet("/locked-returned", () => Result.Error(Locked).ToProblemResult());
        await app.StartAsync();
        return app;
    }

    private static async Task<(HttpStatusCode Status, string Body)> GetAsync(WebApplication app, string path, string language)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.AcceptLanguage.ParseAdd(language);
        var response = await app.GetTestClient().SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static string Detail(string problemBody) => JsonDocument.Parse(problemBody).RootElement.GetProperty("detail").GetString()!;

    private static async Task<string> DetailInDefaultCultureAsync(WebApplication app, string path, string language)
    {
        var (culture, uiCulture) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        try
        {
            return Detail((await GetAsync(app, path, language)).Body);
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, uiCulture);
        }
    }

    [Fact]
    public async Task ReadmeRegistration_AnswersInTheRequestCulture()
    {
        // As in the package README: AddLocalization, the shipped translator, MapStatus, then
        // UseRequestLocalization before UseExceptionHandler.
        await using var app = await StartAsync(
            services =>
            {
                services.AddLocalization();
                services.AddResultProblemDetails<StringLocalizerResultMessageTranslator<TranslatorMessages>>(options =>
                {
                    options.MapStatus(Locked, 423);
                });
            },
            app =>
            {
                app.UseRequestLocalization("en", "nl");
                app.UseExceptionHandler();
            });

        var (status, body) = await GetAsync(app, "/locked", "nl");

        Assert.Equal((HttpStatusCode)423, status);
        Assert.Equal("Het record is vergrendeld.", Detail(body));
    }

    [Theory]
    [InlineData("nl")]
    [InlineData("en")]
    [InlineData("fr")]
    public async Task Describe_EqualsTheHandlersDetail_ForTheShippedTranslator(string language)
    {
        await using var app = await StartAsync(UseShippedTranslator, app =>
        {
            app.UseRequestLocalization("en", "nl", "fr");
            app.UseExceptionHandler();
        });

        var detail = Detail((await GetAsync(app, "/fail", language)).Body);
        var described = (await GetAsync(app, "/describe", language)).Body;

        Assert.Equal(detail, described);
        Assert.EndsWith("; order.unknown", detail);
    }

    [Fact]
    public async Task Describe_EqualsTheHandlersDetail_InDutch()
    {
        await using var app = await StartAsync(UseShippedTranslator, app =>
        {
            app.UseRequestLocalization("en", "nl");
            app.UseExceptionHandler();
        });

        Assert.Equal("Bestelling A-1 bestaat niet.; Totaal 1.5 overschrijdt 2.; Only in English.; order.unknown",
            (await GetAsync(app, "/describe", "nl")).Body);
    }

    [Fact]
    public async Task Describe_EqualsTheHandlersDetail_WithACodeAFieldAndASensitiveParameter()
    {
        await using var app = await StartAsync(UseShippedTranslator, app =>
        {
            app.UseRequestLocalization("en", "nl");
            app.UseExceptionHandler();
        });

        var body = JsonDocument.Parse((await GetAsync(app, "/fail", "nl")).Body).RootElement;
        var described = (await GetAsync(app, "/describe", "nl")).Body;

        Assert.Equal(body.GetProperty("detail").GetString(), described);
        Assert.Equal("order-missing", body.GetProperty("code").GetString());
        Assert.Equal("Bestelling A-1 bestaat niet.", body.GetProperty("errors").GetProperty("lines[0].orderId")[0].GetString());
        // The translator receives the real value; the echoed parameters stay redacted.
        Assert.Contains("Totaal 1.5 overschrijdt 2.", described);
        Assert.Equal(ValidationParameter.RedactedValue,
            body.GetProperty("validation")[1].GetProperty("parameters").GetProperty("total").GetString());
    }

    public static TheoryData<string> PlainTranslators => ["key", "keyWithParameters", "empty", "upper"];

    private static IResultMessageTranslator PlainTranslator(string name) => name switch
    {
        "key" => new KeyResultMessageTranslator(),
        "keyWithParameters" => new KeyWithParametersResultMessageTranslator(),
        "empty" => new EmptyTranslator(),
        "upper" => new UpperCaseTranslator(),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    [Theory]
    [MemberData(nameof(PlainTranslators))]
    public async Task Describe_EqualsTheHandlersDetail_ForAnyTranslator(string name)
    {
        await using var app = await StartAsync(
            services =>
            {
                services.AddResultProblemDetails();
                services.Replace(ServiceDescriptor.Singleton(PlainTranslator(name)));
            },
            app => app.UseExceptionHandler());

        Assert.Equal(Detail((await GetAsync(app, "/fail", "en")).Body), (await GetAsync(app, "/describe", "en")).Body);
    }

    [Fact]
    public async Task UseRequestLocalization_BeforeUseExceptionHandler_TranslatesInTheRequestCulture()
    {
        await using var app = await StartAsync(UseShippedTranslator, app =>
        {
            app.UseRequestLocalization("en", "nl");
            app.UseExceptionHandler();
        });

        Assert.Equal("Het record is vergrendeld.", await DetailInDefaultCultureAsync(app, "/locked", "nl"));
    }

    [Fact]
    public async Task UseRequestLocalization_AfterUseExceptionHandler_TranslatesInTheDefaultCulture()
    {
        // The handler runs after the inner pipeline has unwound, and request localization restored the culture.
        await using var app = await StartAsync(UseShippedTranslator, app =>
        {
            app.UseExceptionHandler();
            app.UseRequestLocalization("en", "nl");
        });

        Assert.Equal("The record is locked.", await DetailInDefaultCultureAsync(app, "/locked", "nl"));
    }

    [Fact]
    public async Task UseRequestLocalization_AfterUseExceptionHandler_StillTranslatesAReturnedProblem()
    {
        // ToProblemResult() writes inside the endpoint, which runs inside request localization.
        await using var app = await StartAsync(UseShippedTranslator, app =>
        {
            app.UseExceptionHandler();
            app.UseRequestLocalization("en", "nl");
        });

        Assert.Equal("Het record is vergrendeld.", await DetailInDefaultCultureAsync(app, "/locked-returned", "nl"));
    }

    [Fact]
    public void TryTranslate_IsFalse_ForTheKeyTranslator()
    {
        IResultMessageTranslator translator = new KeyResultMessageTranslator();

        Assert.False(translator.TryTranslate(ValidationMessage.Create(TranslatorKeys.Cancelled), out var text));
        Assert.Equal("order.cancelled", text);
    }

    [Fact]
    public void TryTranslate_IsFalse_ForTheKeyWithParametersTranslator_WithItsRedactedFallback()
    {
        IResultMessageTranslator translator = new KeyWithParametersResultMessageTranslator();

        Assert.False(translator.TryTranslate(ValidationMessage.Create(SensitiveTotal, 1.5m, 2m), out var text));
        Assert.Equal("order.total (***, 2)", text);
        Assert.Equal(text, translator.Translate(SensitiveTotal, 1.5m, 2m));
    }

    [Fact]
    public void TryTranslate_OnAPlainTranslator_CountsAnEmptyTextOrTheKeyAsMissing()
    {
        var message = ValidationMessage.Create(TranslatorKeys.Cancelled);

        Assert.False(new EmptyTranslator().TryTranslate(message, out var empty));
        Assert.Equal("order.cancelled", empty);
        Assert.False(new EchoKeyTranslator().TryTranslate(message, out var echoed));
        Assert.Equal("order.cancelled", echoed);
        Assert.True(new UpperCaseTranslator().TryTranslate(message, out var upper));
        Assert.Equal("ORDER.CANCELLED", upper);
    }

    [Fact]
    public void TranslateKey_EqualsTranslatingTheMessage()
    {
        IResultMessageTranslator translator = new UpperCaseTranslator();

        Assert.Equal(
            translator.Translate(ValidationMessage.Create(TranslatorKeys.Total, 1.5m, 2m)),
            translator.Translate(TranslatorKeys.Total, 1.5m, 2m));
        Assert.Equal("ORDER.TOTAL:1.5,2", translator.Translate(TranslatorKeys.Total, 1.5m, 2m));
    }

    [Fact]
    public void TranslateKey_FallsBackToTheTranslationKey()
    {
        Assert.Equal("order.cancelled", new EmptyTranslator().Translate(TranslatorKeys.Cancelled));
    }

    [Fact]
    public void TranslateKey_ThrowsForParametersThatDoNotMatchTheKey()
    {
        Assert.Throws<ArgumentException>(() => new UpperCaseTranslator().Translate(TranslatorKeys.Total, "not a number", 2m));
    }

    [Fact]
    public void Describe_JoinsWithTheSeparator_AndIsEmptyForASuccess()
    {
        IResultMessageTranslator translator = new KeyResultMessageTranslator();

        Assert.Equal("order.missing | order.total | order.onlyEnglish | order.unknown", translator.Describe(Failure(), " | "));
        Assert.Equal("", translator.Describe(Result.Ok()));
    }
}
