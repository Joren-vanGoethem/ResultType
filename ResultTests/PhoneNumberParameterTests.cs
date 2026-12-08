using System.Text.RegularExpressions;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

public class PhoneNumberParameterTests
{
    private static readonly ValidationParameter Phone = new("phone", ParameterType.PhoneNumber);

    [Theory]
    [InlineData("+32 470 12 34 56")]
    [InlineData("(02) 123-4567")]
    [InlineData("12345678")]
    [InlineData("+1-800-555-0199")]
    public void ValidNumbers_Pass(string number) => Assert.True(Phone.ValidateValue(number));

    [Theory]
    [InlineData("1234567")]          // shorter than 8 characters
    [InlineData("        ")]         // whitespace only
    [InlineData("")]
    [InlineData("0470 12 34 5x")]    // letter
    [InlineData("+32.470.12.34.56")] // dot is not allowed
    [InlineData("٠١٢٣٤٥٦٧٨")]        // Arabic-Indic digits are not [0-9]
    public void InvalidNumbers_Fail(string number) => Assert.False(Phone.ValidateValue(number));

    [Fact]
    public void NonStringValue_Fails() => Assert.False(Phone.ValidateValue(12345678));

    /// <summary>
    /// The generated regex must accept exactly what the previous runtime-parsed pattern accepted.
    /// </summary>
    [Theory]
    [InlineData("+32 470 12 34 56")]
    [InlineData("(02) 123-4567\n")]
    [InlineData("12345678\t")]
    [InlineData("1234-5678 ext")]
    [InlineData("++++----")]
    [InlineData("12345678\u00A0")]
    public void MatchesThePreviousPattern(string number)
    {
        var previous = !string.IsNullOrWhiteSpace(number) && number.Length >= 8 &&
                       Regex.IsMatch(number, @"^[0-9+\-\s()]*$");

        Assert.Equal(previous, Phone.ValidateValue(number));
    }
}
