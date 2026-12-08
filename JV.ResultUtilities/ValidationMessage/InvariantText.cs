using System;
using System.Globalization;

namespace JV.ResultUtilities.ValidationMessage
{
    /// <summary>
    /// The one place that turns a parameter value into message text. <see cref="IFormattable"/> values
    /// (numbers, dates, times, enums, GUIDs) are formatted with <see cref="CultureInfo.InvariantCulture"/>.
    /// Other values use their own <see cref="object.ToString"/>.
    /// </summary>
    internal static class InvariantText
    {
        public static string Of(object? value) => value switch
        {
            null => string.Empty,
            string text => text,
            IFormattable formattable => FormatInvariant(formattable),
            _ => value.ToString() ?? string.Empty,
        };

        private static string FormatInvariant(IFormattable formattable)
        {
            try
            {
                return formattable.ToString(null, CultureInfo.InvariantCulture);
            }
            catch (FormatException)
            {
                // A custom IFormattable may reject the general (null) format; its plain ToString still describes it.
                return formattable.ToString() ?? string.Empty;
            }
        }
    }
}
