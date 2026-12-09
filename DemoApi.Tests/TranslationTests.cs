using DemoApi.Domain;
using JV.ResultUtilities.Testing;
using JV.ResultUtilities.Validation;
using Tenant.Api.Translations;

namespace DemoApi.Tests;

/// <summary>
/// Checks the DemoApi translations with JV.ResultUtilities.Testing: every key the app can raise, its own and the
/// built-in ones, has a resource in every supported culture whose {n} placeholders match the key's parameters,
/// and no resource is left over.
/// </summary>
public class TranslationTests
{
  // Relative to the test output folder (DemoApi.Tests/bin/<configuration>/<tfm>).
  private const string ResxFolderPath = "../../../../DemoApi/Translations";

  [Fact]
  public void TranslationsCoverEveryValidationKey()
  {
    // The DemoApi assembly and its references: no list of key classes or assembly prefixes to keep up to date.
    var catalog = ValidationKeyCatalog.FromAssemblyClosure(typeof(ValidationKeys).Assembly);
    var resources = ResxTranslationSource.FromDirectory(ResxFolderPath, "Translations");

    TranslationCoverage.Verify(catalog, resources, Culture.SupportedCultures).ThrowIfIncomplete();
  }

  [Fact]
  public void CatalogFindsTheAppKeysAndTheBuiltInKeys()
  {
    var catalog = ValidationKeyCatalog.FromAssemblyClosure(typeof(ValidationKeys).Assembly);

    Assert.Contains(ValidationKeys.User.NotFound, catalog.Keys);
    Assert.Contains(BuiltInValidationKeys.MaxLength, catalog.Keys);
    Assert.Empty(catalog.Failures);
  }
}
