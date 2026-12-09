using System.Net;
using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AspNetCoreTests;

/// <summary>Issue #41: <c>Key (p1, p2)</c> for hosts that have no translations.</summary>
public class KeyWithParametersResultMessageTranslatorTests
{
    private static readonly ValidationKeyDefinition Between = ValidationKeyDefinition
        .Create("Order.QuantityBetween").WithIntParameter("Min").WithDecimalParameter("Max");

    private static readonly KeyWithParametersResultMessageTranslator Translator = new();

    [Fact]
    public void WithParameters_RendersTheKeyAndTheInvariantParameters()
    {
        var message = ValidationMessage.Create(Between, 1, 2.5m);

        Assert.Equal("Order.QuantityBetween (1, 2.5)", Translator.Translate(message));
    }

    [Fact]
    public void WithoutParameters_RendersTheKeyAlone()
    {
        Assert.Equal("Gadget.NameRequired", Translator.Translate(ValidationMessage.Create(GadgetKeys.NameRequired)));
    }

    [Fact]
    public async Task AsTheHostTranslator_FillsDetailAndTheValidationMessage()
    {
        var id = Guid.Parse("3f2c0000-0000-0000-0000-000000000041");
        await using var app = await TestApp.StartAsync(
            s => s.Replace(ServiceDescriptor.Singleton<IResultMessageTranslator, KeyWithParametersResultMessageTranslator>()),
            a => a.MapGet("/gadgets/{id:guid}", (Guid id) => Result.Error(GadgetKeys.NotFound, id).ToProblemResult()));

        var response = await app.Client.GetAsync($"/gadgets/{id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await TestApp.ReadProblemAsync(response);
        Assert.Equal($"Gadget.NotFound ({id})", body.GetProperty("detail").GetString());
        Assert.Equal($"Gadget.NotFound ({id})", body.GetProperty("validation")[0].GetProperty("message").GetString());
    }
}
