using System;
using System.Collections.Generic;
using System.Linq;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;

namespace JV.ResultUtilities
{
    /// <summary>
    /// The failure case of <see cref="ResultUnion{T}"/>: the validation messages of a failed result.
    /// Match it with <c>ResultFailure f</c> in a switch over <c>result.AsUnion()</c>.
    /// </summary>
    /// <remarks>
    /// A struct that holds the result's own message list, so matching a failure copies nothing and
    /// allocates nothing. <c>default(ResultFailure)</c> has no messages.
    /// </remarks>
    public readonly struct ResultFailure
    {
        private readonly IReadOnlyList<ValidationMessage.ValidationMessage>? _messages;

        /// <summary>Wraps the already materialised messages of a failed result without copying them.</summary>
        internal ResultFailure(IReadOnlyList<ValidationMessage.ValidationMessage> messages) => _messages = messages;

        /// <summary>The messages that made the result fail, in order.</summary>
        public IReadOnlyList<ValidationMessage.ValidationMessage> Messages => _messages ?? [];

        /// <summary>
        /// The translation keys of <see cref="Messages"/>, in order: the same list as <see cref="ResultType.Keys"/>
        /// of the result.
        /// </summary>
        public IReadOnlyList<string> Keys => ResultType.KeysOf(Messages);

        /// <summary>
        /// True when at least one message carries <paramref name="key"/>, compared on
        /// <see cref="ValidationKeyDefinition.Key"/> as <c>result.HasError(key)</c> does. Use it in a guard:
        /// <c>ResultFailure f when f.HasError(NotFound) =&gt; ...</c>.
        /// </summary>
        public bool HasError(ValidationKeyDefinition key)
        {
            ArgumentNullException.ThrowIfNull(key);
            return HasError(key.Key);
        }

        /// <summary>True when at least one message has exactly this key string.</summary>
        public bool HasError(string key)
        {
            ArgumentNullException.ThrowIfNull(key);
            return Messages.Any(m => ResultExtensions.KeyOf(m) == key);
        }
    }
}
