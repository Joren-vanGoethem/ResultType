using System.Collections.Generic;
using JV.ResultUtilities.ValidationMessage;

namespace JV.ResultUtilities.Extensions
{
    public static class TranslationKeyBuilderExtensions
    {
        extension(ValidationKeyDefinition definition)
        {
            public ValidationKeyDefinition WithStringParameter(string name, object? defaultValue = null)
            {
                var parameters = new List<ValidationParameter>(definition.Parameters)
                {
                    new ValidationParameter(name, ParameterType.String, defaultValue)
                };

                return ValidationKeyDefinition.Create(definition.Key, definition.TranslationKey, parameters.ToArray());
            }

            public ValidationKeyDefinition WithIntParameter(string name, object? defaultValue = null)
            {
                var parameters = new List<ValidationParameter>(definition.Parameters)
                {
                    new ValidationParameter(name, ParameterType.Integer, defaultValue)
                };

                return ValidationKeyDefinition.Create(definition.Key, definition.TranslationKey, parameters.ToArray());
            }

            public ValidationKeyDefinition WithDecimalParameter(string name, object? defaultValue = null)
            {
                var parameters = new List<ValidationParameter>(definition.Parameters)
                {
                    new ValidationParameter(name, ParameterType.Decimal, defaultValue)
                };

                return ValidationKeyDefinition.Create(definition.Key, definition.TranslationKey, parameters.ToArray());
            }

            public ValidationKeyDefinition WithDateTimeParameter(string name, object? defaultValue = null)
            {
                var parameters = new List<ValidationParameter>(definition.Parameters)
                {
                    new ValidationParameter(name, ParameterType.DateTime, defaultValue)
                };

                return ValidationKeyDefinition.Create(definition.Key, definition.TranslationKey, parameters.ToArray());
            }

            public ValidationKeyDefinition WithTimeOnlyParameter(string name, object? defaultValue = null)
            {
                var parameters = new List<ValidationParameter>(definition.Parameters)
                {
                    new ValidationParameter(name, ParameterType.TimeOnly, defaultValue)
                };

                return ValidationKeyDefinition.Create(definition.Key, definition.TranslationKey, parameters.ToArray());
            }

            public ValidationKeyDefinition WithDateOnlyParameter(string name, object? defaultValue = null)
            {
                var parameters = new List<ValidationParameter>(definition.Parameters)
                {
                    new ValidationParameter(name, ParameterType.DateOnly, defaultValue)
                };

                return ValidationKeyDefinition.Create(definition.Key, definition.TranslationKey, parameters.ToArray());
            }

            public ValidationKeyDefinition WithBooleanParameter(string name, object? defaultValue = null)
            {
                var parameters = new List<ValidationParameter>(definition.Parameters)
                {
                    new ValidationParameter(name, ParameterType.Boolean, defaultValue)
                };

                return ValidationKeyDefinition.Create(definition.Key, definition.TranslationKey, parameters.ToArray());
            }

            public ValidationKeyDefinition WithGuidParameter(string name, object? defaultValue = null)
            {
                var parameters = new List<ValidationParameter>(definition.Parameters)
                {
                    new ValidationParameter(name, ParameterType.Guid, defaultValue)
                };

                return ValidationKeyDefinition.Create(definition.Key, definition.TranslationKey, parameters.ToArray());
            }

            public ValidationKeyDefinition WithEnumParameter(string name, object? defaultValue = null)
            {
                var parameters = new List<ValidationParameter>(definition.Parameters)
                {
                    new ValidationParameter(name, ParameterType.Enum, defaultValue)
                };

                return ValidationKeyDefinition.Create(definition.Key, definition.TranslationKey, parameters.ToArray());
            }

            public ValidationKeyDefinition WithUriParameter(string name, object? defaultValue = null)
            {
                var parameters = new List<ValidationParameter>(definition.Parameters)
                {
                    new ValidationParameter(name, ParameterType.Uri, defaultValue)
                };

                return ValidationKeyDefinition.Create(definition.Key, definition.TranslationKey, parameters.ToArray());
            }

            public ValidationKeyDefinition WithTimeSpanParameter(string name, object? defaultValue = null)
            {
                var parameters = new List<ValidationParameter>(definition.Parameters)
                {
                    new ValidationParameter(name, ParameterType.TimeSpan, defaultValue)
                };

                return ValidationKeyDefinition.Create(definition.Key, definition.TranslationKey, parameters.ToArray());
            }

            public ValidationKeyDefinition WithEmailParameter(string name, object? defaultValue = null)
            {
                var parameters = new List<ValidationParameter>(definition.Parameters)
                {
                    new ValidationParameter(name, ParameterType.Email, defaultValue)
                };

                return ValidationKeyDefinition.Create(definition.Key, definition.TranslationKey, parameters.ToArray());
            }

            public ValidationKeyDefinition WithPhoneNumberParameter(string name, object? defaultValue = null)
            {
                var parameters = new List<ValidationParameter>(definition.Parameters)
                {
                    new ValidationParameter(name, ParameterType.PhoneNumber, defaultValue)
                };

                return ValidationKeyDefinition.Create(definition.Key, definition.TranslationKey, parameters.ToArray());
            }
        }
    }
}