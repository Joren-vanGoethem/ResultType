using System;
using System.Globalization;
using System.Net.Mail;
using System.Text.Json.Serialization;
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

        /// <summary>
        /// The text that stands in for a sensitive parameter's value wherever the library renders parameters
        /// for logs and diagnostics: <see cref="ValidationMessage.MapToErrorMessage"/>, the exception message,
        /// <c>ToStringWithParameters()</c> and <see cref="ValidationMessage.RedactedParameters"/>.
        /// </summary>
        public const string RedactedValue = "***";

        public string Name { get; }
        public ParameterType Type { get; }
        public object? DefaultValue { get; }

        /// <summary>
        /// True when the value must not appear in exception text, logs, the parameters a problem body echoes or a
        /// message serialized to JSON. Those show <see cref="RedactedValue"/> instead. A translator still receives the real value through
        /// <see cref="ValidationMessage.Parameters"/> and <see cref="ValidationMessage.NamedParameters"/>.
        /// </summary>
        public bool IsSensitive { get; }

        /// <summary>
        /// The type a value of this <see cref="ParameterType.Enum"/> parameter must be an instance of, set by
        /// <see cref="ValidationParameter(string, System.Type, object?, bool)"/>. Null for every other parameter, and
        /// for an <see cref="ParameterType.Enum"/> parameter that accepts any <see cref="System.Enum"/> value.
        /// Not serialized: System.Text.Json cannot write a <see cref="System.Type"/>, and a serialized result keeps
        /// the wire shape it had before this property existed.
        /// </summary>
        [JsonIgnore]
        public Type? EnumType { get; }

        public ValidationParameter(string name, ParameterType type, object? defaultValue = null)
            : this(name, type, defaultValue, isSensitive: false)
        {
        }

        /// <summary>Creates a parameter, marked sensitive when <paramref name="isSensitive"/> is true (see <see cref="IsSensitive"/>).</summary>
        public ValidationParameter(string name, ParameterType type, object? defaultValue, bool isSensitive)
            : this(name, type, defaultValue, isSensitive, enumType: null)
        {
        }

        /// <summary>
        /// Creates a <see cref="ParameterType.Enum"/> parameter that accepts instances of
        /// <paramref name="enumType"/> only: an enum, or an enum-like class such as a smart enum, whose
        /// <see cref="object.ToString"/> names the value. The value is formatted like any other parameter: an
        /// <see cref="IFormattable"/> with the invariant culture, anything else with its own <c>ToString()</c>.
        /// Marked sensitive when <paramref name="isSensitive"/> is true (see <see cref="IsSensitive"/>).
        /// </summary>
        public ValidationParameter(string name, Type enumType, object? defaultValue = null, bool isSensitive = false)
            : this(name, ParameterType.Enum, defaultValue, isSensitive, enumType ?? throw new ArgumentNullException(nameof(enumType)))
        {
        }

        private ValidationParameter(string name, ParameterType type, object? defaultValue, bool isSensitive, Type? enumType)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Type = type;
            DefaultValue = defaultValue;
            IsSensitive = isSensitive;
            EnumType = enumType;
        }

        /// <summary>This parameter marked sensitive, with its <see cref="EnumType"/> kept; itself when it already is.</summary>
        internal ValidationParameter AsSensitive() =>
            IsSensitive ? this : new ValidationParameter(Name, Type, DefaultValue, isSensitive: true, EnumType);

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
                ParameterType.Enum => IsEnumValue(value),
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

        /// <summary>
        /// Any <see cref="System.Enum"/> when no <see cref="EnumType"/> is declared; otherwise an instance of it.
        /// A value is never accepted for having a useful <c>ToString()</c> alone: an anonymous object or a record
        /// has one too, and accepting it would swallow a property bag passed for a one-parameter key.
        /// </summary>
        private bool IsEnumValue(object value) => EnumType is null ? value is Enum : EnumType.IsInstanceOfType(value);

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