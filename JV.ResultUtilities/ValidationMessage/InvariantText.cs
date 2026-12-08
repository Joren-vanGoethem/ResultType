using System;
using System.Globalization;

namespace JV.ResultUtilities.ValidationMessage
{
    /// <summary>
    /// The one place that turns a parameter value into message text. Culture-sensitive values
    /// (numbers, dates, times) are formatted with <see cref="CultureInfo.InvariantCulture"/>.
    /// </summary>
    internal static class InvariantText
    {
        public static string Of(object? value) => value switch
        {
            null => string.Empty,
            string text => text,
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty,
        };
    }
}
