using System;
using JV.ResultUtilities.ValidationMessage;

namespace JV.ResultUtilities.Extensions
{
    // Inside JV.ResultUtilities.* the bare name resolves to the ValidationMessage *namespace*; an alias
    // declared inside this namespace takes precedence and restores the type.
    using ValidationMessage = JV.ResultUtilities.ValidationMessage.ValidationMessage;

    /// <summary>
    /// One response header a key declares with <see cref="ProblemMetadataExtensions.WithResponseHeader(ValidationKeyDefinition, string, string)"/>:
    /// its name and how its value is made from the message being answered. Stored in the key's metadata under
    /// <see cref="ValidationKeyMetadata.ResponseHeaders"/>; a computed value is a delegate, which lives in process
    /// only and needs no reflection, so it is safe in a trimmed or Native AOT app.
    /// </summary>
    public sealed class ResponseHeaderDeclaration
    {
        private readonly Func<ValidationMessage, string> _value;

        internal ResponseHeaderDeclaration(string name, Func<ValidationMessage, string> value, string? constantValue)
        {
            Name = name;
            _value = value;
            ConstantValue = constantValue;
        }

        /// <summary>The header name as declared, e.g. <c>X-RateLimit-Policy</c>. Header names compare case-insensitively.</summary>
        public string Name { get; }

        /// <summary>The value when the key declared a fixed one; null when the value is computed per message.</summary>
        public string? ConstantValue { get; }

        /// <summary>The header value for <paramref name="message"/>.</summary>
        /// <exception cref="InvalidOperationException">The computed value is null or contains a line break.</exception>
        public string Render(ValidationMessage message)
        {
            if (message == null) throw new ArgumentNullException(nameof(message));

            var value = _value(message);
            if (value == null)
                throw new InvalidOperationException($"The value of response header '{Name}' for key '{message.TranslationKey}' is null.");
            if (!IsValidValue(value))
                throw new InvalidOperationException($"The value of response header '{Name}' for key '{message.TranslationKey}' contains a line break or NUL.");

            return value;
        }

        /// <summary>
        /// A header value may not contain CR, LF or NUL: they would end the header or the response head
        /// (response splitting), and servers reject them.
        /// </summary>
        internal static bool IsValidValue(string value) => value.IndexOfAny(['\r', '\n', '\0']) < 0;

        /// <summary>An RFC 9110 field name: one or more token characters.</summary>
        internal static bool IsValidName(string name)
        {
            if (name.Length == 0) return false;
            foreach (var c in name)
            {
                if (!IsTokenChar(c)) return false;
            }

            return true;
        }

        private static bool IsTokenChar(char c) =>
            c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9')
                or '!' or '#' or '$' or '%' or '&' or '\'' or '*' or '+' or '-' or '.' or '^' or '_' or '`' or '|' or '~';
    }
}
