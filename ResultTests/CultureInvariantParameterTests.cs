using System.Globalization;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

/// <summary>
/// <see cref="ValidationMessage.Parameters"/> must read the same whatever culture the creating thread
/// runs under, and string input must validate the same way under every culture.
/// </summary>
public class CultureInvariantParameterTests
{
    public static TheoryData<string> Cultures => ["en-US", "nl-BE", "de-CH", "fr-FR", "tr-TR", "ar-SA"];

    private static T InCulture<T>(string name, Func<T> action)
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo(name);
        try
        {
            return action();
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    private static string Format(string culture, ValidationKeyDefinition key, object value)
        => InCulture(culture, () => ValidationMessage.Create(key, value).Parameters[0]);

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Decimal_FormatsWithInvariantSeparator(string culture)
    {
        var key = ValidationKeyDefinition.Create("k").WithDecimalParameter("max");

        Assert.Equal("1.5", Format(culture, key, 1.5m));
        Assert.Equal("1234.25", Format(culture, key, 1234.25d));
        Assert.Equal("0.5", Format(culture, key, 0.5f));
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Integer_FormatsWithInvariantDigitsAndSign(string culture)
    {
        var key = ValidationKeyDefinition.Create("k").WithIntParameter("count");

        Assert.Equal("1234567", Format(culture, key, 1234567));
        Assert.Equal("-42", Format(culture, key, -42L));
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void DatesAndTimes_FormatWithInvariantCulture(string culture)
    {
        Assert.Equal("12/08/2026 14:30:00",
            Format(culture, ValidationKeyDefinition.Create("k").WithDateTimeParameter("at"), new DateTime(2026, 12, 8, 14, 30, 0)));
        Assert.Equal("12/08/2026",
            Format(culture, ValidationKeyDefinition.Create("k").WithDateOnlyParameter("on"), new DateOnly(2026, 12, 8)));
        Assert.Equal("14:30",
            Format(culture, ValidationKeyDefinition.Create("k").WithTimeOnlyParameter("at"), new TimeOnly(14, 30)));
        Assert.Equal("01:30:00",
            Format(culture, ValidationKeyDefinition.Create("k").WithTimeSpanParameter("timeout"), TimeSpan.FromMinutes(90)));
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void StringInput_ValidatesTheSameUnderEveryCulture(string culture)
    {
        var amount = ValidationKeyDefinition.Create("k").WithDecimalParameter("amount");
        var day = ValidationKeyDefinition.Create("k").WithDateOnlyParameter("day");
        var at = ValidationKeyDefinition.Create("k").WithDateTimeParameter("at");
        var timeout = ValidationKeyDefinition.Create("k").WithTimeSpanParameter("timeout");

        InCulture(culture, () =>
        {
            Assert.True(amount.ValidateParameters("1.5"));
            Assert.False(amount.ValidateParameters("abc"));
            Assert.True(day.ValidateParameters("2026-12-08"));
            Assert.True(at.ValidateParameters("2026-12-08T14:30:00"));
            Assert.True(timeout.ValidateParameters("01:30:00"));
            return 0;
        });
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void StringInput_IsKeptVerbatim(string culture)
    {
        var key = ValidationKeyDefinition.Create("k").WithDecimalParameter("amount");

        Assert.Equal("1.5", Format(culture, key, "1.5"));
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Lenient_FormatsWithInvariantCulture(string culture)
    {
        var parameters = InCulture(culture,
            () => ValidationMessage.CreateLenient(ValidationKeyDefinition.Create("k"), 1.5m, new DateOnly(2026, 12, 8), null).Parameters);

        Assert.Equal(["1.5", "12/08/2026", ""], parameters);
    }

    [Fact]
    public void NamedParameters_KeepTheRawValueForLocalizedFormatting()
    {
        var key = ValidationKeyDefinition.Create("k").WithDecimalParameter("max");

        var message = InCulture("nl-BE", () => ValidationMessage.Create(key, 1.5m));

        Assert.Equal(1.5m, message.NamedParameters["max"]);
    }

    [Fact]
    public void MapToErrorMessage_IsCultureIndependent()
    {
        var key = ValidationKeyDefinition.Create("Amount.TooHigh").WithDecimalParameter("max");

        var text = InCulture("nl-BE", () => ValidationMessage.Create(key, 1.5m).MapToErrorMessage());

        Assert.Equal("ValidationKey: Amount.TooHigh Parameters: 1.5", text);
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void IntegerStringInput_ValidatesTheSameUnderEveryCulture(string culture)
    {
        var key = ValidationKeyDefinition.Create("k").WithIntParameter("count");

        InCulture(culture, () =>
        {
            Assert.True(key.ValidateParameters("-42"));
            Assert.False(key.ValidateParameters("1.5"));
            return 0;
        });
    }

    [Theory]
    [InlineData("nl-BE", "25/12/2026")]
    [InlineData("fr-FR", "25/12/2026")]
    [InlineData("de-CH", "25.12.2026")]
    public void CultureFormattedDateString_IsRejected(string culture, string day)
    {
        var key = ValidationKeyDefinition.Create("k").WithDateOnlyParameter("day");

        Assert.False(InCulture(culture, () => key.ValidateParameters(day)));
        Assert.Throws<ArgumentException>(() => InCulture(culture, () => ValidationMessage.Create(key, day)));
    }

    [Theory]
    [InlineData("nl-BE", "1.234,5")]
    [InlineData("fr-FR", "1 234,5")]
    public void CultureFormattedDecimalString_IsRejected(string culture, string amount)
    {
        var key = ValidationKeyDefinition.Create("k").WithDecimalParameter("amount");

        Assert.False(InCulture(culture, () => key.ValidateParameters(amount)));
    }

    [Fact]
    public void CommaDecimalString_PassesAsGroupedNumberAndIsKeptVerbatim()
    {
        // NumberStyles.Number allows thousands separators, so "1,5" validates (as 15). The text is kept as passed.
        var key = ValidationKeyDefinition.Create("k").WithDecimalParameter("amount");

        Assert.Equal("1,5", Format("nl-BE", key, "1,5"));
    }

    public enum Severity { Low, High }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void OtherFormattableValues_FormatInvariantly(string culture)
    {
        var parameters = InCulture(culture, () => ValidationMessage.CreateLenient(
            ValidationKeyDefinition.Create("k"),
            Severity.High,
            Guid.Parse("6f9619ff-8b86-d011-b42d-00cf4fc964ff"),
            new DateTimeOffset(2026, 12, 8, 14, 30, 0, TimeSpan.FromHours(1))).Parameters);

        Assert.Equal(["High", "6f9619ff-8b86-d011-b42d-00cf4fc964ff", "12/08/2026 14:30:00 +01:00"], parameters);
    }

    private sealed class RejectsGeneralFormat : IFormattable
    {
        public string ToString(string? format, IFormatProvider? formatProvider) => throw new FormatException();
        public override string ToString() => "plain";
    }

    [Fact]
    public void FormattableThatRejectsNullFormat_FallsBackToToString()
    {
        var message = ValidationMessage.CreateLenient(ValidationKeyDefinition.Create("k"), new RejectsGeneralFormat());

        Assert.Equal(["plain"], message.Parameters);
    }

    [Fact]
    public void SurplusLenientValues_AreKeyedByInvariantIndex()
    {
        var message = InCulture("ar-SA",
            () => ValidationMessage.CreateLenient(ValidationKeyDefinition.Create("k"), "a", "b"));

        Assert.Equal(["0", "1"], message.NamedParameters.Keys);
    }
}
