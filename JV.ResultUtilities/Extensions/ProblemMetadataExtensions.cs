using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using JV.ResultUtilities.ValidationMessage;

namespace JV.ResultUtilities.Extensions
{
    /// <summary>
    /// Typed access to the response facts a key declares besides its status: a machine-readable problem code,
    /// response headers and <c>Retry-After</c>. Like <see cref="HttpStatusCodeExtensions"/>, they are plain
    /// <see cref="ValidationKeyDefinition.Metadata"/> entries, so domain code declares them next to the key
    /// without a web dependency, every later <c>With…</c> call keeps them, and any transport can read them. The
    /// ASP.NET Core package writes them on every problem response it answers.
    /// </summary>
    public static class ProblemMetadataExtensions
    {
        /// <summary>The header <c>WithRetryAfter</c> sets.</summary>
        public const string RetryAfterHeader = "Retry-After";

        private static readonly IReadOnlyList<ResponseHeaderDeclaration> NoHeaders = [];

        extension(ValidationKeyDefinition definition)
        {
            /// <summary>
            /// Returns a copy of <paramref name="definition"/> whose <see cref="ValidationKeyDefinition.Metadata"/>
            /// carries <paramref name="code"/> under <see cref="ValidationKeyMetadata.ProblemCode"/>: a stable,
            /// machine-readable code such as <c>rate_limited</c> that a client branches on instead of the
            /// translated text. Calling it again replaces the earlier code.
            /// </summary>
            /// <exception cref="ArgumentException"><paramref name="code"/> is null, empty or whitespace.</exception>
            public ValidationKeyDefinition WithProblemCode(string code)
            {
                if (definition == null) throw new ArgumentNullException(nameof(definition));
                if (string.IsNullOrWhiteSpace(code))
                    throw new ArgumentException($"'{nameof(code)}' cannot be null or whitespace.", nameof(code));

                return definition.WithMetadata(ValidationKeyMetadata.ProblemCode, code);
            }

            /// <summary>Reads the code stored by <c>WithProblemCode</c>.</summary>
            public bool TryGetProblemCode([NotNullWhen(true)] out string? code)
            {
                if (definition == null) throw new ArgumentNullException(nameof(definition));
                return definition.TryGetMetadata(ValidationKeyMetadata.ProblemCode, out code);
            }

            /// <summary>The code the key declares, or null when it declares none.</summary>
            public string? GetProblemCode()
                => definition.TryGetProblemCode(out var code) ? code : null;

            /// <summary>
            /// Returns a copy of <paramref name="definition"/> that declares the response header
            /// <paramref name="name"/> with the fixed <paramref name="value"/>, stored under
            /// <see cref="ValidationKeyMetadata.ResponseHeaders"/>. Declaring a name again (compared
            /// case-insensitively) replaces the earlier value in its place.
            /// </summary>
            /// <exception cref="ArgumentException"><paramref name="name"/> is not a valid header name, or <paramref name="value"/> contains a line break or NUL.</exception>
            public ValidationKeyDefinition WithResponseHeader(string name, string value)
            {
                if (value == null) throw new ArgumentNullException(nameof(value));
                if (!ResponseHeaderDeclaration.IsValidValue(value))
                    throw new ArgumentException("A header value cannot contain CR, LF or NUL.", nameof(value));

                return AddHeader(definition, name, _ => value, value);
            }

            /// <summary>
            /// Returns a copy of <paramref name="definition"/> that declares the response header
            /// <paramref name="name"/>, whose value <paramref name="value"/> computes from the message being
            /// answered, e.g. <c>m =&gt; m.NamedParameters["limit"]?.ToString() ?? "0"</c>. The delegate is kept in
            /// process; it needs no reflection, so it is safe in a trimmed or Native AOT app. It sees the real
            /// parameter values, sensitive ones included, so do not echo a sensitive parameter into a header.
            /// Declaring a name again (compared case-insensitively) replaces the earlier value in its place.
            /// </summary>
            /// <exception cref="ArgumentException"><paramref name="name"/> is not a valid header name.</exception>
            public ValidationKeyDefinition WithResponseHeader(string name, Func<ValidationMessage.ValidationMessage, string> value)
            {
                if (value == null) throw new ArgumentNullException(nameof(value));
                return AddHeader(definition, name, value, constantValue: null);
            }

            /// <summary>
            /// The headers declared with <c>WithResponseHeader</c>, in declaration order; empty when the key
            /// declares none. <c>Retry-After</c> from <c>WithRetryAfter</c> is not in this list; read it with
            /// <c>GetRetryAfter</c>, or read both, rendered, with <c>message.ResolveResponseHeaders()</c>.
            /// </summary>
            public IReadOnlyList<ResponseHeaderDeclaration> GetResponseHeaders()
            {
                if (definition == null) throw new ArgumentNullException(nameof(definition));
                return definition.TryGetMetadata<IReadOnlyList<ResponseHeaderDeclaration>>(ValidationKeyMetadata.ResponseHeaders, out var headers)
                    ? headers
                    : NoHeaders;
            }

            /// <summary>
            /// Returns a copy of <paramref name="definition"/> whose <see cref="ValidationKeyDefinition.Metadata"/>
            /// carries <paramref name="delay"/> under <see cref="ValidationKeyMetadata.RetryAfter"/>. A response
            /// for the key carries <c>Retry-After</c> in delay-seconds, rounded up to the next whole second
            /// (1.2 s → <c>2</c>), so a client never retries early. <see cref="TimeSpan.Zero"/> sends <c>0</c>,
            /// "retry now". It replaces a <c>Retry-After</c> declared with <c>WithResponseHeader</c>.
            /// </summary>
            /// <exception cref="ArgumentOutOfRangeException"><paramref name="delay"/> is negative; <c>Retry-After</c> has no negative form.</exception>
            public ValidationKeyDefinition WithRetryAfter(TimeSpan delay)
            {
                if (definition == null) throw new ArgumentNullException(nameof(definition));
                if (delay < TimeSpan.Zero)
                    throw new ArgumentOutOfRangeException(nameof(delay), delay, "Retry-After cannot be negative.");

                return definition.WithMetadata(ValidationKeyMetadata.RetryAfter, delay);
            }

            /// <summary>Reads the delay stored by <c>WithRetryAfter</c>.</summary>
            public bool TryGetRetryAfter(out TimeSpan delay)
            {
                if (definition == null) throw new ArgumentNullException(nameof(definition));
                return definition.TryGetMetadata(ValidationKeyMetadata.RetryAfter, out delay);
            }

            /// <summary>The delay the key declares, or null when it declares none.</summary>
            public TimeSpan? GetRetryAfter()
                => definition.TryGetRetryAfter(out var delay) ? delay : null;
        }

        extension(ValidationMessage.ValidationMessage message)
        {
            /// <summary>Shortcut for <c>message.KeyDefinition.TryGetProblemCode(...)</c>.</summary>
            public bool TryGetProblemCode([NotNullWhen(true)] out string? code)
            {
                if (message == null) throw new ArgumentNullException(nameof(message));
                return message.KeyDefinition.TryGetProblemCode(out code);
            }

            /// <summary>Shortcut for <c>message.KeyDefinition.GetProblemCode()</c>.</summary>
            public string? GetProblemCode()
                => message.KeyDefinition.GetProblemCode();

            /// <summary>
            /// The headers a response for this message carries, as name and value: each header the key declares,
            /// in declaration order, with its value rendered for this message, then <c>Retry-After</c> from
            /// <c>WithRetryAfter</c> in delay-seconds, which replaces a declared <c>Retry-After</c>.
            /// </summary>
            /// <exception cref="InvalidOperationException">A computed header value is null or contains a line break.</exception>
            public IReadOnlyList<KeyValuePair<string, string>> ResolveResponseHeaders()
            {
                if (message == null) throw new ArgumentNullException(nameof(message));

                var key = message.KeyDefinition;
                var hasRetryAfter = key.TryGetRetryAfter(out var delay);
                var resolved = new List<KeyValuePair<string, string>>();
                foreach (var header in key.GetResponseHeaders())
                {
                    if (hasRetryAfter && string.Equals(header.Name, RetryAfterHeader, StringComparison.OrdinalIgnoreCase))
                        continue;
                    resolved.Add(new KeyValuePair<string, string>(header.Name, header.Render(message)));
                }

                if (hasRetryAfter)
                    resolved.Add(new KeyValuePair<string, string>(RetryAfterHeader, ToDelaySeconds(delay)));

                return resolved;
            }
        }

        /// <summary>
        /// <paramref name="delay"/> as RFC 9110 delay-seconds, rounded up to the next whole second. Integer
        /// arithmetic on ticks, so <c>30 s</c> is exactly <c>30</c> and <see cref="TimeSpan.MaxValue"/> does not overflow.
        /// </summary>
        internal static string ToDelaySeconds(TimeSpan delay)
        {
            var seconds = delay.Ticks / TimeSpan.TicksPerSecond;
            if (delay.Ticks % TimeSpan.TicksPerSecond != 0) seconds++;
            return seconds.ToString(CultureInfo.InvariantCulture);
        }

        private static ValidationKeyDefinition AddHeader(
            ValidationKeyDefinition definition, string name, Func<ValidationMessage.ValidationMessage, string> value, string? constantValue)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            if (name == null || !ResponseHeaderDeclaration.IsValidName(name))
                throw new ArgumentException($"'{name}' is not a valid HTTP header name: use one or more RFC 9110 token characters.", nameof(name));

            var header = new ResponseHeaderDeclaration(name, value, constantValue);
            var headers = new List<ResponseHeaderDeclaration>(definition.GetResponseHeaders());
            var index = headers.FindIndex(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase));
            if (index < 0) headers.Add(header);
            else headers[index] = header;

            IReadOnlyList<ResponseHeaderDeclaration> stored = headers.AsReadOnly();
            return definition.WithMetadata(ValidationKeyMetadata.ResponseHeaders, stored);
        }
    }
}
