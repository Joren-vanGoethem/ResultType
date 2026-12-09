using System.Globalization;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.Testing;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests.Testing;

/// <summary>
/// Pins <see cref="TranslationCoverage"/> (issue #48): missing keys, per-culture gaps, extra resources, and a
/// resource whose <c>{n}</c> placeholders do not match the key's parameter count.
/// </summary>
public class TranslationCoverageTests
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en");
    private static readonly CultureInfo Nl = CultureInfo.GetCultureInfo("nl");

    private static readonly ValidationKeyDefinition NameTooLong = ValidationKeyDefinition
        .Create("User.NameTooLong").WithStringParameter("Name").WithIntParameter("MaxLength");

    private static readonly ValidationKeyDefinition NameEmpty = ValidationKeyDefinition.Create("User.NameEmpty");

    private static readonly ValidationKeyCatalog Catalog = ValidationKeyCatalog.From([NameTooLong, NameEmpty]);

    /// <summary>Translations held in memory, by culture name ("" for the neutral resources).</summary>
    private sealed class InMemorySource(Dictionary<string, Dictionary<string, string>> byCulture) : ITranslationSource
    {
        public IReadOnlyDictionary<string, string> GetEntries(CultureInfo culture) =>
            byCulture.TryGetValue(culture.Name, out var entries) ? entries : new Dictionary<string, string>();
    }

    private static InMemorySource Source(params (string Culture, string Key, string Text)[] entries) =>
        new(entries.GroupBy(e => e.Culture).ToDictionary(g => g.Key, g => g.ToDictionary(e => e.Key, e => e.Text)));

    private static TranslationCoverageReport Verify(InMemorySource source, params CultureInfo[] cultures) =>
        TranslationCoverage.Verify(Catalog, source, cultures);

    private static readonly (string, string, string)[] CompleteEnglish =
    [
        ("en", "User.NameTooLong", "name {0} is longer than {1} characters"),
        ("en", "User.NameEmpty", "name cannot be empty"),
    ];

    [Fact]
    public void CompleteTranslations_AreComplete()
    {
        var report = Verify(Source(CompleteEnglish), En);

        Assert.True(report.IsComplete, report.ToString());
        report.ThrowIfIncomplete();
        Assert.Equal("Translation coverage of 2 key(s) in en: complete.", report.ToString());
    }

    [Theory]
    [InlineData("name {0} is too long")]
    [InlineData("name is too long")]
    [InlineData("name {0} is longer than {2} characters")]
    [InlineData("{0} {1} {2}")]
    public void ResourceWhosePlaceholdersDoNotMatchTheParameterCount_IsReported(string text)
    {
        var report = Verify(Source(("en", "User.NameTooLong", text), ("en", "User.NameEmpty", "empty")), En);

        var issue = Assert.Single(report.Issues);
        Assert.Equal(TranslationIssueKind.PlaceholderMismatch, issue.Kind);
        Assert.Equal("User.NameTooLong", issue.TranslationKey);
        Assert.Equal(En, issue.Culture);
        Assert.EndsWith("key User.NameTooLong declares 2 parameter(s) (Name, MaxLength), so it needs {0} to {1}.", issue.Detail);
    }

    [Fact]
    public void PlaceholderMismatch_QuotesTheTextAndTheIndicesItUses()
    {
        var report = Verify(Source(("en", "User.NameTooLong", "{0} vs {2}"), ("en", "User.NameEmpty", "empty")), En);

        Assert.Equal(
            "[en] User.NameTooLong: \"{0} vs {2}\" uses {0}, {2}; key User.NameTooLong declares 2 parameter(s) (Name, MaxLength), so it needs {0} to {1}.",
            Assert.Single(report.Issues).ToString());
    }

    [Fact]
    public void ParameterlessKeyWithAPlaceholder_IsReported()
    {
        var report = Verify(Source(("en", "User.NameTooLong", "{0} {1}"), ("en", "User.NameEmpty", "{0} cannot be empty")), En);

        Assert.Equal("\"{0} cannot be empty\" uses {0}; key User.NameEmpty declares no parameters, so it needs no placeholder.",
            Assert.Single(report.Issues).Detail);
    }

    [Theory]
    [InlineData("name {0,-10} is longer than {1:N0} characters")]
    [InlineData("{1} before {0}")]
    [InlineData("{0} {0} and {{literal}} {1}")]
    public void FormatItemsWithAlignmentFormatOrEscapes_CountByIndex(string text)
    {
        var report = Verify(Source(("en", "User.NameTooLong", text), ("en", "User.NameEmpty", "{{0}} is literal")), En);

        Assert.True(report.IsComplete, report.ToString());
    }

    [Theory]
    [InlineData("name {0 is too long {1}")]
    [InlineData("name {} {0} {1}")]
    [InlineData("name } {0} {1}")]
    public void InvalidFormatString_IsReported(string text)
    {
        var report = Verify(Source(("en", "User.NameTooLong", text), ("en", "User.NameEmpty", "empty")), En);

        Assert.Equal(TranslationIssueKind.InvalidFormat, Assert.Single(report.Issues).Kind);
    }

    [Theory]
    [InlineData("name must be { not empty")]
    [InlineData("use {braces} here")]
    public void TextOfAKeyWithoutParameters_IsPlainText(string text)
    {
        // StringLocalizerResultMessageTranslator returns such a text as written, without string.Format.
        var report = Verify(Source(("en", "User.NameTooLong", "{0} {1}"), ("en", "User.NameEmpty", text)), En);

        Assert.True(report.IsComplete, report.ToString());
    }

    [Fact]
    public void KeyNoCultureTranslates_IsMissing()
    {
        var report = Verify(Source(("en", "User.NameEmpty", "empty"), ("nl", "User.NameEmpty", "leeg")), En, Nl);

        var issue = Assert.Single(report.Issues);
        Assert.Equal(new TranslationIssue(TranslationIssueKind.MissingKey, "User.NameTooLong", null, "no culture translates this key."), issue);
    }

    [Fact]
    public void KeyOneCultureLacks_IsACultureGap()
    {
        var report = Verify(Source([.. CompleteEnglish, ("nl", "User.NameEmpty", "leeg")]), En, Nl);

        var issue = Assert.Single(report.Issues);
        Assert.Equal(TranslationIssueKind.CultureGap, issue.Kind);
        Assert.Equal("[nl] User.NameTooLong: translated in en, but not here.", issue.ToString());
    }

    [Fact]
    public void ResourceNoKeyUses_IsExtra()
    {
        var report = Verify(Source([.. CompleteEnglish, ("en", "User.Removed", "gone")]), En);

        Assert.Equal("[en] User.Removed: no key in the catalog uses this resource.", Assert.Single(report.Issues).ToString());
    }

    [Fact]
    public void SpecificCulture_FallsBackToItsParentAndTheNeutralResources()
    {
        var source = Source(("", "User.NameEmpty", "name cannot be empty"), ("nl", "User.NameTooLong", "naam {0} is langer dan {1}"));

        var report = Verify(source, CultureInfo.GetCultureInfo("nl-BE"));

        Assert.True(report.IsComplete, report.ToString());
    }

    [Fact]
    public void KeysSharingATranslationKey_AreEachCheckedAgainstTheResource()
    {
        var withField = NameTooLong.WithFieldName("name");
        var oneParameter = ValidationKeyDefinition.Create("User.NameTooLongShort", "User.NameTooLong").WithStringParameter("Name");
        var catalog = ValidationKeyCatalog.From([NameTooLong, withField, oneParameter]);

        var report = TranslationCoverage.Verify(catalog, Source(("en", "User.NameTooLong", "{0} {1}")), [En]);

        Assert.Equal(1, report.KeyCount);
        var issue = Assert.Single(report.Issues);
        Assert.Contains("key User.NameTooLongShort declares 1 parameter(s) (Name), so it needs {0}.", issue.Detail);
    }

    [Fact]
    public void ThrowIfIncomplete_ThrowsTheReportGroupedByKind()
    {
        var source = Source(("en", "User.NameTooLong", "{0}"), ("en", "User.Removed", "gone"), ("nl", "User.NameTooLong", "{0} {1}"));

        var report = Verify(source, En, Nl);

        var e = Assert.Throws<ResultAssertionException>(report.ThrowIfIncomplete);
        Assert.Equal(string.Join(Environment.NewLine,
            "Translation coverage of 2 key(s) in en, nl: 3 issue(s).",
            "Missing in every culture:",
            "  - User.NameEmpty: no culture translates this key.",
            "Not used by any key:",
            "  - [en] User.Removed: no key in the catalog uses this resource.",
            "Placeholders do not match the key's parameters:",
            "  - [en] User.NameTooLong: \"{0}\" uses {0}; key User.NameTooLong declares 2 parameter(s) (Name, MaxLength), so it needs {0} to {1}."),
            e.Message);
    }

    [Fact]
    public void NoCultures_IsAnArgumentError()
    {
        Assert.Throws<ArgumentException>(() => Verify(Source(CompleteEnglish)));
    }
}

/// <summary>Pins <see cref="ResxTranslationSource"/>: file naming, string-only entries and a clear error for a wrong path.</summary>
public sealed class ResxTranslationSourceTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("jv-resx-");

    public void Dispose() => _directory.Delete(recursive: true);

    private void WriteResx(string fileName, string data) =>
        File.WriteAllText(Path.Combine(_directory.FullName, fileName),
            $"""<?xml version="1.0" encoding="utf-8"?><root><resheader name="resmimetype"><value>text/microsoft-resx</value></resheader>{data}</root>""");

    [Fact]
    public void ReadsTheCultureFileAndTheNeutralFile()
    {
        WriteResx("Messages.resx", """<data name="A" xml:space="preserve"><value>neutral</value></data>""");
        WriteResx("Messages.nl-BE.resx", """<data name="A" xml:space="preserve"><value>Vlaams {0}</value></data>""");
        var source = ResxTranslationSource.FromDirectory(_directory.FullName, "Messages");

        Assert.Equal("neutral", source.GetEntries(CultureInfo.InvariantCulture)["A"]);
        Assert.Equal("Vlaams {0}", source.GetEntries(CultureInfo.GetCultureInfo("nl-BE"))["A"]);
        Assert.Empty(source.GetEntries(CultureInfo.GetCultureInfo("fr")));
    }

    [Fact]
    public void ReadFile_KeepsStringResourcesOnly()
    {
        WriteResx("Messages.en.resx", """
            <data name="Text" xml:space="preserve"><value>hello</value></data>
            <data name="Typed" type="System.String, mscorlib"><value>typed</value></data>
            <data name="Empty"><value /></data>
            <data name="Icon" type="System.Resources.ResXFileRef, System.Windows.Forms"><value>icon.png;System.Byte[]</value></data>
            <data name="Blob" mimetype="application/x-microsoft.net.object.binary.base64"><value>AAEAAAD/////</value></data>
            """);

        var entries = ResxTranslationSource.ReadFile(Path.Combine(_directory.FullName, "Messages.en.resx"));

        Assert.Equal(new Dictionary<string, string> { ["Text"] = "hello", ["Typed"] = "typed", ["Empty"] = "" }, entries);
    }

    [Fact]
    public void MissingDirectory_FailsWithItsFullPath()
    {
        var missing = Path.Combine(_directory.FullName, "nope");

        var e = Assert.Throws<DirectoryNotFoundException>(() => ResxTranslationSource.FromDirectory(missing, "Messages"));

        Assert.Contains(missing, e.Message);
    }

    [Fact]
    public void VerifiesAgainstRealResxFiles()
    {
        WriteResx("Messages.en.resx", """<data name="User.EmailInvalid" xml:space="preserve"><value>email is invalid</value></data>""");
        var key = ValidationKeyDefinition.Create("User.EmailInvalid").WithStringParameter("Email");

        var report = TranslationCoverage.Verify(ValidationKeyCatalog.From([key]),
            ResxTranslationSource.FromDirectory(_directory.FullName, "Messages"), [CultureInfo.GetCultureInfo("en")]);

        Assert.Equal(TranslationIssueKind.PlaceholderMismatch, Assert.Single(report.Issues).Kind);
    }
}
