using System.Diagnostics;
using DemoApi.Endpoints;
using DemoApi.Translations;
using DemoApi.Validation;
using JV.ResultUtilities.AspNetCore;
using Microsoft.AspNetCore.Http.Features;
using Tenant.Api.Translations;

namespace DemoApi;

public class Startup
{
  private IConfiguration Configuration { get; }

  public Startup(IConfiguration configuration)
  {
    Configuration = configuration;
  }
  
  /// <summary>
  /// Configures the services for the API, such as authorization, controllers, cors, mediatr, swagger, localization, etc
  /// </summary>
  /// <param name="services"></param>
  /// <exception cref="InvalidOperationException"></exception>
  public void ConfigureServices(IServiceCollection services)
  {
    services.AddHttpClient();
    services.AddHttpContextAccessor();

    services.AddEndpointsApiExplorer();
    services.AddLocalization();

    services.Configure<RequestLocalizationOptions>(options =>
    {
      var supportedCultures = Culture.SupportedCultures
        .Select(c => c.TwoLetterISOLanguageName)
        .ToArray();

      options.SetDefaultCulture(Culture.Default.TwoLetterISOLanguageName)
        .AddSupportedCultures(supportedCultures)
        .AddSupportedUICultures(supportedCultures);
    });
    
    // ResultException -> ProblemDetails, translated from Translations.*.resx by the package's IStringLocalizer
    // translator. There is no neutral Translations.resx, so a key missing in the request culture falls back to
    // the default culture, then to the key. The status comes from the key (see ValidationKeys.User.NotFound),
    // so controllers call ThrowIfFailure() and nothing else.
    services.AddResultProblemDetails<StringLocalizerResultMessageTranslator<Translations.Translations>>();
    services.Configure<StringLocalizerResultMessageTranslatorOptions>(options => options.DefaultCulture = Culture.Default);

    // Every AbstractValidator<T> in this assembly runs against matching action arguments before the action,
    // and against minimal API arguments on endpoints marked WithResultValidation() (see MinimalUserEndpoints).
    services.AddResultValidation(typeof(Startup).Assembly);

    services.AddControllers();
  }

  /// <summary>
  /// Configures the API, such as adding the swagger, exception middleware, request localization, etc
  /// </summary>
  /// <param name="app"></param>
  /// <param name="environment"></param>
  public async Task ConfigureAsync(WebApplication app, string[] args)
  {
    app.UseCors();
    app.UseHttpsRedirection();
    
    // Sets the culture per request. It must run before UseExceptionHandler: the handler translates after the
    // inner pipeline has unwound, so a later UseRequestLocalization has already restored the default culture.
    app.UseRequestLocalization();
    
    app.UseExceptionHandler();
    app.UseStatusCodePages();
    app.UseRouting();
    
    app.UseAuthentication();
    app.UseAuthorization();
    
    app.MapControllers();
    app.MapMinimalUserEndpoints();
    
    app.Run();
  }
}
