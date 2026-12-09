using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.ValidationMessage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCoreTests;

internal static class ProblemTypeKeys
{
    public static readonly ValidationKeyDefinition Failed = ValidationKeyDefinition.Create("ProblemType.Failed");
}

[ApiController]
[Route("problem-types")]
public sealed class ProblemTypesController : ControllerBase
{
    [HttpGet("mvc/{status:int}")]
    public IActionResult FrameworkProblem(int status) => Problem(statusCode: status);
}

/// <summary>
/// Issue #49: the package and ASP.NET Core agree on <c>type</c>. The framework's tables
/// (<c>ProblemDetailsDefaults</c>, and MVC's <c>ClientErrorMapping</c>) are internal, so each status is read from
/// the body the framework itself writes.
/// </summary>
public class ResultProblemTypesTests
{
    private static Task<TestApp> StartAsync(Action<ResultProblemDetailsOptions>? options = null) => TestApp.StartAsync(
        s =>
        {
            s.AddControllers().AddApplicationPart(typeof(TestApp).Assembly);
            s.Configure<ResultProblemDetailsOptions>(o => options?.Invoke(o));
        },
        app =>
        {
            app.MapControllers();
            app.MapGet("/problem-types/results/{status:int}", (int status) => Results.Problem(statusCode: status));
            app.MapGet("/problem-types/service/{status:int}", (int status, HttpContext http) =>
            {
                http.Response.StatusCode = status;
                return http.RequestServices.GetRequiredService<IProblemDetailsService>()
                    .WriteAsync(new ProblemDetailsContext { HttpContext = http });
            });
            app.MapGet("/problem-types/package/{status:int}", (int status, HttpContext http, IResultProblemDetailsFactory factory) =>
                Results.Problem(factory.Create(http, Result.Error(ProblemTypeKeys.Failed), status)));
            app.MapGet("/problem-types/unexpected", IResult () => throw new InvalidOperationException("boom"));
        });

    private static async Task<string?> TypeAsync(TestApp app, string url)
    {
        using var response = await app.Client.GetAsync(url);
        var body = await TestApp.ReadProblemAsync(response);
        return body.TryGetProperty("type", out var type) ? type.GetString() : null;
    }

    [Theory]
    [InlineData("/problem-types/results/")]
    [InlineData("/problem-types/service/")]
    [InlineData("/problem-types/mvc/")]
    public async Task EveryStatusTheFrameworkTypes_ThePackageTypesTheSame(string frameworkRoute)
    {
        await using var app = await StartAsync();

        var typed = 0;
        foreach (var status in Enumerable.Range(400, 200))
        {
            var framework = await TypeAsync(app, frameworkRoute + status);
            if (framework is null)
                continue;

            typed++;
            Assert.Equal((status, framework), (status, ResultProblemTypes.For(status)));
            Assert.Equal((status, framework), (status, await TypeAsync(app, "/problem-types/package/" + status)));
        }

        // .NET 11 types 26 of these statuses; a framework that typed none would pass the loop vacuously.
        Assert.True(typed >= 12, $"the framework typed only {typed} statuses");
    }

    [Fact]
    public async Task Status422_MatchesTheFramework()
    {
        await using var app = await StartAsync();

        Assert.Equal("https://tools.ietf.org/html/rfc4918#section-11.2", ResultProblemTypes.For(422));
        Assert.Equal(await TypeAsync(app, "/problem-types/results/422"), await TypeAsync(app, "/problem-types/package/422"));
    }

    [Fact]
    public void StatusOnlyThePackageTypes_AndAnUncoveredStatus()
    {
        Assert.Equal("https://tools.ietf.org/html/rfc4918#section-11.3", ResultProblemTypes.For(423));
        Assert.Equal(ResultProblemTypes.AboutBlank, ResultProblemTypes.For(418));
        Assert.Equal("about:blank", ResultProblemTypes.AboutBlank);
    }

    [Fact]
    public async Task GenericBodyOfAnUnexpectedException_TakesItsTypeFromTheSameTable()
    {
        await using var app = await StartAsync(o =>
        {
            o.HandleUnexpectedExceptions = true;
            o.UnexpectedExceptionStatus = 502;
        });

        Assert.Equal("https://tools.ietf.org/html/rfc9110#section-15.6.3", ResultProblemTypes.For(502));
        Assert.Equal(ResultProblemTypes.For(502), await TypeAsync(app, "/problem-types/unexpected"));
    }
}
