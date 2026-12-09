using System.Net;
using System.Reflection;
using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace AspNetCoreTests;

/// <summary>
/// Pins issue #37 at the ASP.NET Core boundary: a status declared before a <c>With…Parameter</c> builder
/// still drives the response. The builders are discovered by reflection, so a builder added later is covered.
/// </summary>
public class KeyStatusOrderIndependenceTests
{
    private static readonly MethodInfo[] ParameterBuilders = typeof(TranslationKeyBuilderExtensions)
        .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Where(m => !m.IsGenericMethodDefinition // WithEnumParameter<TEnum> takes a type argument; EnumLikeParameterTests covers it
                    && m.Name.StartsWith("With", StringComparison.Ordinal)
                    && m.Name.EndsWith("Parameter", StringComparison.Ordinal)
                    && m.ReturnType == typeof(ValidationKeyDefinition))
        .ToArray();

    public static TheoryData<string> Builders => new(ParameterBuilders.Select(m => m.Name));

    private static ValidationKeyDefinition Build(ValidationKeyDefinition key, string builder) =>
        (ValidationKeyDefinition)ParameterBuilders.Single(m => m.Name == builder).Invoke(null, [key, "value", null])!;

    [Fact]
    public void Discovery_FindsTheBuilders()
    {
        Assert.Equal(Enum.GetValues<ParameterType>().Length, ParameterBuilders.Length);
    }

    [Theory]
    [MemberData(nameof(Builders))]
    public void WithHttpStatus_BeforeOrAfterBuilder_IsReadBack(string builder)
    {
        var bare = ValidationKeyDefinition.Create("User.NotFound");

        var statusFirst = Build(bare.WithHttpStatus(404), builder);
        var statusLast = Build(bare, builder).WithHttpStatus(404);

        Assert.True(statusFirst.TryGetHttpStatus(out var first));
        Assert.True(statusLast.TryGetHttpStatus(out var last));
        Assert.Equal(404, first);
        Assert.Equal(404, last);
        Assert.Single(statusFirst.Parameters);
    }

    [Fact]
    public async Task Handler_Answers404_WhenStatusIsDeclaredBeforeTheParameter()
    {
        var notFound = ValidationKeyDefinition.Create("User.NotFound")
            .WithHttpStatusCode(HttpStatusCode.NotFound)
            .WithGuidParameter("id");
        await using var app = await TestApp.StartAsync(_ => { }, web => web.MapGet("/users/{id:guid}", (Guid id) =>
        {
            Result.Error(notFound, id).ThrowIfFailure();
            return Results.Ok();
        }));

        var response = await app.Client.GetAsync($"/users/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await TestApp.ReadProblemAsync(response);
        Assert.Equal(404, problem.GetProperty("status").GetInt32());
        Assert.Equal("Not Found", problem.GetProperty("title").GetString());
    }
}
