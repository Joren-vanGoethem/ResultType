using System;
using System.Collections.Generic;
using System.Linq;

namespace JV.ResultUtilities.Extensions
{
    /// <summary>
    /// Attaches the field a failure is about to every message of a result, at the point where the field is known:
    /// <c>return Result.Error(TagInvalid, tag).AtField($"tags[{i}]");</c>. See
    /// <see cref="ValidationMessage.ValidationMessage.AtField"/> for the message form and
    /// <see cref="ValidationMessage.ValidationMessage.Field"/> for how the field is resolved.
    /// </summary>
    public static class ResultFieldExtensions
    {
        extension(Result result)
        {
            /// <summary>
            /// Returns a copy of <paramref name="result"/> whose every message carries <paramref name="field"/>
            /// (<see cref="ValidationMessage.ValidationMessage.AtField"/>), replacing any field a message had,
            /// whether from <c>AtField</c>, a field parameter or the key's <c>FieldName</c>. A successful result has
            /// no message to carry it and comes back as it is.
            /// </summary>
            /// <exception cref="ArgumentException"><paramref name="field"/> is null, empty or whitespace.</exception>
            public Result AtField(string field)
            {
                if (result == null) throw new ArgumentNullException(nameof(result));
                var messages = WithField(result.ValidationMessages, field);

                return result.IsSuccessful ? result : Result.Create(messages);
            }
        }

        // Kept as a classic extension method: compiled from an extension block, its static form would carry a
        // bogus 'notnull' constraint on T in metadata and warn CS8714 for a nullable type argument
        // (dotnet/roslyn#79896), as ResultExtensions.Ensure does. The extension form is unaffected.
        /// <summary>
        /// <see cref="AtField(Result, string)"/> for a <see cref="Result{T}"/>: a failure comes back as a failure
        /// of the same type, a success as it is.
        /// </summary>
        /// <exception cref="ArgumentException"><paramref name="field"/> is null, empty or whitespace.</exception>
        public static Result<T> AtField<T>(this Result<T> result, string field)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            var messages = WithField(result.ValidationMessages, field);

            return result.IsSuccessful ? result : Result<T>.Create(default!, messages);
        }

        /// <summary>Each message's <c>AtField(field)</c> copy; checks <paramref name="field"/> even when there are none.</summary>
        private static ValidationMessage.ValidationMessage[] WithField(
            IReadOnlyList<ValidationMessage.ValidationMessage> messages, string field)
        {
            if (string.IsNullOrWhiteSpace(field))
                throw new ArgumentException($"'{nameof(field)}' cannot be null or whitespace.", nameof(field));

            return messages.Select(m => m.AtField(field)).ToArray();
        }
    }
}
