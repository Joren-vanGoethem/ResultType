using JV.ResultUtilities.ValidationMessage;

namespace JV.ResultUtilities.Extensions
{
    /// <summary>
    /// Builders that append a typed parameter to a key. Each returns a copy that keeps the key's
    /// <see cref="ValidationKeyDefinition.FieldName"/> and <see cref="ValidationKeyDefinition.Metadata"/>,
    /// so they can be called before or after <c>WithFieldName</c>, <c>WithMetadata</c> and
    /// <c>WithHttpStatusCode</c>.
    /// </summary>
    public static class TranslationKeyBuilderExtensions
    {
        extension(ValidationKeyDefinition definition)
        {
            public ValidationKeyDefinition WithStringParameter(string name, object? defaultValue = null)
                => definition.WithParameter(new ValidationParameter(name, ParameterType.String, defaultValue));

            public ValidationKeyDefinition WithIntParameter(string name, object? defaultValue = null)
                => definition.WithParameter(new ValidationParameter(name, ParameterType.Integer, defaultValue));

            public ValidationKeyDefinition WithDecimalParameter(string name, object? defaultValue = null)
                => definition.WithParameter(new ValidationParameter(name, ParameterType.Decimal, defaultValue));

            public ValidationKeyDefinition WithDateTimeParameter(string name, object? defaultValue = null)
                => definition.WithParameter(new ValidationParameter(name, ParameterType.DateTime, defaultValue));

            public ValidationKeyDefinition WithTimeOnlyParameter(string name, object? defaultValue = null)
                => definition.WithParameter(new ValidationParameter(name, ParameterType.TimeOnly, defaultValue));

            public ValidationKeyDefinition WithDateOnlyParameter(string name, object? defaultValue = null)
                => definition.WithParameter(new ValidationParameter(name, ParameterType.DateOnly, defaultValue));

            public ValidationKeyDefinition WithBooleanParameter(string name, object? defaultValue = null)
                => definition.WithParameter(new ValidationParameter(name, ParameterType.Boolean, defaultValue));

            public ValidationKeyDefinition WithGuidParameter(string name, object? defaultValue = null)
                => definition.WithParameter(new ValidationParameter(name, ParameterType.Guid, defaultValue));

            public ValidationKeyDefinition WithEnumParameter(string name, object? defaultValue = null)
                => definition.WithParameter(new ValidationParameter(name, ParameterType.Enum, defaultValue));

            public ValidationKeyDefinition WithUriParameter(string name, object? defaultValue = null)
                => definition.WithParameter(new ValidationParameter(name, ParameterType.Uri, defaultValue));

            public ValidationKeyDefinition WithTimeSpanParameter(string name, object? defaultValue = null)
                => definition.WithParameter(new ValidationParameter(name, ParameterType.TimeSpan, defaultValue));

            public ValidationKeyDefinition WithEmailParameter(string name, object? defaultValue = null)
                => definition.WithParameter(new ValidationParameter(name, ParameterType.Email, defaultValue));

            public ValidationKeyDefinition WithPhoneNumberParameter(string name, object? defaultValue = null)
                => definition.WithParameter(new ValidationParameter(name, ParameterType.PhoneNumber, defaultValue));
        }

        // Kept as a classic extension method: compiled from an extension block, its static form would carry a
        // wrong nullable byte on TEnum (dotnet/roslyn#79896), the reason ResultExtensions.Ensure is classic too.
        /// <summary>
        /// Adds a <see cref="ParameterType.Enum"/> parameter that accepts instances of
        /// <typeparamref name="TEnum"/> only: an enum, or an enum-like class such as a smart enum whose
        /// <see cref="object.ToString"/> names the value. Unlike <c>WithEnumParameter(name)</c>, a value of
        /// another enum type is rejected.
        /// </summary>
        public static ValidationKeyDefinition WithEnumParameter<TEnum>(this ValidationKeyDefinition definition,
            string name, object? defaultValue = null)
            => definition.WithParameter(new ValidationParameter(name, typeof(TEnum), defaultValue));
    }
}
