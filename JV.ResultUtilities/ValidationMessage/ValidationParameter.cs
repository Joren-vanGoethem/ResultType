using System;
using System.Globalization;
using System.Net.Mail;
using System.Text.RegularExpressions;

namespace JV.ResultUtilities.ValidationMessage
{
    public enum ParameterType
    {
        String,
        Integer,
        Decimal,
        DateTime,
        TimeOnly,
        DateOnly,
        Boolean,
        Guid,
        Enum,
        Uri,
        TimeSpan,
        Email,
        PhoneNumber
    }

    public partial class ValidationParameter
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        public string Name { get; }
        public ParameterType Type { get; }
        public object? DefaultValue { get; }

        public ValidationParameter(string name, ParameterType type, object? defaultValue = null)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Type = type;
            DefaultValue = defaultValue;
        }

        public bool ValidateValue(object? value = null)
        {
            value ??= DefaultValue;
            if (value == null)
                return false;

            return Type switch
            {
                ParameterType.String => value is string,
                ParameterType.Integer => value is int || value is long ||
                                         int.TryParse(InvariantText.Of(value), NumberStyles.Integer, Invariant, out _),
                ParameterType.Decimal => value is float || value is double || value is decimal ||
                                         decimal.TryParse(InvariantText.Of(value), NumberStyles.Number, Invariant, out _),
                ParameterType.DateTime => value is DateTime ||
                                          DateTime.TryParse(InvariantText.Of(value), Invariant, DateTimeStyles.None, out _),
                ParameterType.TimeOnly => value is TimeOnly ||
                                          TimeOnly.TryParse(InvariantText.Of(value), Invariant, DateTimeStyles.None, out _),
                ParameterType.DateOnly => value is DateOnly ||
                                          DateOnly.TryParse(InvariantText.Of(value), Invariant, DateTimeStyles.None, out _),
                ParameterType.Boolean => value is bool || bool.TryParse(InvariantText.Of(value), out _),
                ParameterType.Guid => value is Guid || Guid.TryParse(InvariantText.Of(value), out _),
                ParameterType.Enum => value is Enum,
                ParameterType.Uri => value is Uri || Uri.TryCreate(InvariantText.Of(value), UriKind.Absolute, out _),
                ParameterType.TimeSpan => value is TimeSpan || TimeSpan.TryParse(InvariantText.Of(value), Invariant, out _),
                ParameterType.Email => value is string s && IsValidEmail(s),
                ParameterType.PhoneNumber => value is string p && IsValidPhoneNumber(p),
                _ => false
            };
        }

        /// <summary>
        /// Formats <paramref name="value"/> for <see cref="ValidationMessage.Parameters"/>. Always uses
        /// <see cref="CultureInfo.InvariantCulture"/>, so the text does not depend on the culture of the thread
        /// that created the message. String input to numeric and date parameters is parsed the same way.
        /// </summary>
        public string FormatValue(object value)
        {
            if (!ValidateValue(value))
                throw new ArgumentException($"Value is not valid for parameter type {Type}", nameof(value));

            return InvariantText.Of(value);
        }

        private static bool IsValidEmail(string email)
        {
            try
            {
                var addr = new MailAddress(email);
                return addr.Address == email;
            }
            catch (FormatException) // other exceptions will be thrown, we only want to catch FormatException
            {
                return false;
            }
        }

        private static bool IsValidPhoneNumber(string phoneNumber)
        {
            // Basic validation - can be enhanced based on specific requirements
            return !string.IsNullOrWhiteSpace(phoneNumber) &&
                   phoneNumber.Length >= 8 &&
                   PhoneNumberCharacters().IsMatch(phoneNumber);
        }

        /// <summary>Digits, '+', '-', whitespace and parentheses only. Built at compile time.</summary>
        [GeneratedRegex(@"^[0-9+\-\s()]*$")]
        private static partial Regex PhoneNumberCharacters();
    }
}