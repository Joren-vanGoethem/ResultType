using System;
using System.Collections.Generic;
using System.Net;
using JV.ResultUtilities.ValidationMessage;

namespace JV.ResultUtilities.Extensions
{
    /// <summary>
    /// Well-known <see cref="ValidationKeyDefinition.Metadata"/> entry names the library itself defines.
    /// Consumers may add their own; these are the ones the typed helpers read.
    /// </summary>
    public static class ValidationKeyMetadata
    {
        /// <summary>Stores a <see cref="System.Net.HttpStatusCode"/>. Written by <c>WithHttpStatusCode</c>.</summary>
        public const string HttpStatusCode = "http.status";

        /// <summary>
        /// Stores the <see cref="int"/> priority of a key's status when a failure carries several statuses.
        /// Written by <c>WithHttpStatusPriority</c>.
        /// </summary>
        public const string HttpStatusPriority = "http.status.priority";

        /// <summary>
        /// Stores the <see cref="string"/> name of the parameter whose value is the field a message failed on,
        /// e.g. <c>tags[2]</c>. Written by <c>WithFieldParameter</c>; read by <c>ValidationMessage.Field</c>.
        /// </summary>
        public const string FieldParameter = "field.parameter";

        /// <summary>
        /// Stores the <see cref="string"/> machine-readable code a client branches on, e.g. <c>rate_limited</c>.
        /// Written by <c>WithProblemCode</c>; the ASP.NET Core package writes it as the problem body's <c>code</c>.
        /// </summary>
        public const string ProblemCode = "problem.code";

        /// <summary>
        /// Stores the <see cref="IReadOnlyList{T}"/> of <see cref="ResponseHeaderDeclaration"/> a response for the
        /// key carries. Written by <c>WithResponseHeader</c>.
        /// </summary>
        public const string ResponseHeaders = "http.headers";

        /// <summary>
        /// Stores the <see cref="System.TimeSpan"/> a client should wait before retrying, sent as
        /// <c>Retry-After</c>. Written by <c>WithRetryAfter</c>.
        /// </summary>
        public const string RetryAfter = "http.retry-after";
    }

    /// <summary>
    /// Typed access to the HTTP status a key wants an API to answer with. <see cref="HttpStatusCode"/> is a
    /// base-library type, so declaring the status next to the key in domain code adds no web dependency;
    /// the API layer's exception handler reads it back and no longer needs a per-controller
    /// <c>HasError(key) → NotFound()</c> ladder.
    /// </summary>
    public static class HttpStatusCodeExtensions
    {
        extension(ValidationKeyDefinition definition)
        {
            /// <summary>
            /// Returns a copy of <paramref name="definition"/> whose <see cref="ValidationKeyDefinition.Metadata"/>
            /// carries <paramref name="statusCode"/> under <see cref="ValidationKeyMetadata.HttpStatusCode"/>.
            /// </summary>
            public ValidationKeyDefinition WithHttpStatusCode(HttpStatusCode statusCode)
            {
                if (definition == null) throw new ArgumentNullException(nameof(definition));
                return definition.WithMetadata(ValidationKeyMetadata.HttpStatusCode, statusCode);
            }

            /// <summary>
            /// Reads the status stored by <see cref="WithHttpStatusCode"/>. Also accepts an <see cref="int"/>
            /// stored directly through <c>WithMetadata</c>, so a key annotated by hand still resolves.
            /// </summary>
            public bool TryGetHttpStatusCode(out HttpStatusCode statusCode)
            {
                if (definition == null) throw new ArgumentNullException(nameof(definition));

                if (definition.TryGetMetadata<HttpStatusCode>(ValidationKeyMetadata.HttpStatusCode, out statusCode))
                    return true;

                if (definition.TryGetMetadata<int>(ValidationKeyMetadata.HttpStatusCode, out var numeric))
                {
                    statusCode = (HttpStatusCode)numeric;
                    return true;
                }

                statusCode = default;
                return false;
            }

            /// <summary>The status the key declares, or null when it declares none.</summary>
            public HttpStatusCode? GetHttpStatusCode()
                => definition.TryGetHttpStatusCode(out var code) ? code : null;

            /// <summary>
            /// Returns a copy of <paramref name="definition"/> whose <see cref="ValidationKeyDefinition.Metadata"/>
            /// carries <paramref name="priority"/> under <see cref="ValidationKeyMetadata.HttpStatusPriority"/>.
            /// When a failure carries several messages, the status of the key with the highest priority wins;
            /// a key without one has priority 0, so a negative priority yields to every other key. See
            /// <see cref="HttpStatusSelection"/> for the whole rule.
            /// </summary>
            public ValidationKeyDefinition WithHttpStatusPriority(int priority)
            {
                if (definition == null) throw new ArgumentNullException(nameof(definition));
                return definition.WithMetadata(ValidationKeyMetadata.HttpStatusPriority, priority);
            }

            /// <summary>Reads the priority stored by <see cref="WithHttpStatusPriority"/>.</summary>
            public bool TryGetHttpStatusPriority(out int priority)
            {
                if (definition == null) throw new ArgumentNullException(nameof(definition));
                return definition.TryGetMetadata(ValidationKeyMetadata.HttpStatusPriority, out priority);
            }

            /// <summary>The priority the key declares, or null when it declares none.</summary>
            public int? GetHttpStatusPriority()
                => definition.TryGetHttpStatusPriority(out var priority) ? priority : null;
        }

        extension(ValidationMessage.ValidationMessage message)
        {
            /// <summary>Shortcut for <c>message.KeyDefinition.TryGetHttpStatusCode(...)</c>.</summary>
            public bool TryGetHttpStatusCode(out HttpStatusCode statusCode)
            {
                if (message == null) throw new ArgumentNullException(nameof(message));
                return message.KeyDefinition.TryGetHttpStatusCode(out statusCode);
            }

            /// <summary>Shortcut for <c>message.KeyDefinition.GetHttpStatusCode()</c>.</summary>
            public HttpStatusCode? GetHttpStatusCode()
                => message.KeyDefinition.GetHttpStatusCode();
        }

        extension(ResultType result)
        {
            /// <summary>
            /// The single status an API should answer a failed result with, when its messages declare one.
            /// Only messages whose key declares a status take part. Among them the key with the highest
            /// <see cref="WithHttpStatusPriority"/> wins (0 when a key declares none); on a tie the
            /// numerically highest status wins, so a 5xx outranks a 4xx and a 409 outranks a 404. Returns
            /// false on success or when no message declares a status, and the caller falls back to its
            /// default (typically 400). The ASP.NET Core exception handler applies the same rule through
            /// <see cref="HttpStatusSelection"/>.
            /// </summary>
            public bool TryGetHttpStatusCode(out HttpStatusCode statusCode)
            {
                if (result == null) throw new ArgumentNullException(nameof(result));

                var declared = DeclaredStatuses(result.ValidationMessages);
                if (declared.Count == 0)
                {
                    statusCode = default;
                    return false;
                }

                statusCode = (HttpStatusCode)HttpStatusSelection.SelectStatus(declared);
                return true;
            }

            /// <summary>Nullable form of <see cref="TryGetHttpStatusCode(ResultType, out HttpStatusCode)"/>.</summary>
            public HttpStatusCode? GetHttpStatusCode()
                => result.TryGetHttpStatusCode(out var code) ? code : null;
        }

        private static List<(ValidationMessage.ValidationMessage Message, int Status)> DeclaredStatuses(
            IReadOnlyList<ValidationMessage.ValidationMessage> messages)
        {
            var declared = new List<(ValidationMessage.ValidationMessage Message, int Status)>(messages.Count);
            foreach (var message in messages)
            {
                if (message.TryGetHttpStatusCode(out var code))
                    declared.Add((message, (int)code));
            }

            return declared;
        }
    }
}
