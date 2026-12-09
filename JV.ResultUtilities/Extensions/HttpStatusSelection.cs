using System;
using System.Collections.Generic;

namespace JV.ResultUtilities.Extensions
{
    // Inside JV.ResultUtilities.* the bare name resolves to the ValidationMessage *namespace*; an alias
    // declared inside this namespace takes precedence and restores the type.
    using ValidationMessage = JV.ResultUtilities.ValidationMessage.ValidationMessage;

    /// <summary>
    /// The one rule that picks a failed result's HTTP status from its messages. Both
    /// <see cref="HttpStatusCodeExtensions.TryGetHttpStatusCode(ResultType, out System.Net.HttpStatusCode)"/>
    /// and the ASP.NET Core package's <c>ResultProblemDetailsOptions.SelectStatus</c> call it, so the core
    /// and the exception handler answer the same status for the same candidates.
    /// </summary>
    /// <remarks>
    /// Each candidate is ranked by, in order:
    /// <list type="number">
    /// <item><description>the caller's <c>precedence</c> for its message (higher wins; 0 when the caller passes none);</description></item>
    /// <item><description>the priority its key declares with
    /// <see cref="HttpStatusCodeExtensions.WithHttpStatusPriority"/> (higher wins; 0 when the key declares none);</description></item>
    /// <item><description>its status (higher wins), so a 5xx outranks a 4xx and a 409 outranks a 404.</description></item>
    /// </list>
    /// The highest-ranked candidate's status is the answer. Candidates that tie on all three have the same
    /// status, so which of them wins does not matter.
    /// </remarks>
    public static class HttpStatusSelection
    {
        private static readonly Func<ValidationMessage, int> NoPrecedence = static _ => 0;

        /// <summary>
        /// Applies the rule to <paramref name="candidates"/>: the highest declared priority wins, then the
        /// highest status.
        /// </summary>
        /// <exception cref="ArgumentException"><paramref name="candidates"/> is empty.</exception>
        public static int SelectStatus(IReadOnlyList<(ValidationMessage Message, int Status)> candidates)
            => SelectStatus(candidates, NoPrecedence);

        /// <summary>
        /// Applies the rule with a <paramref name="precedence"/> that ranks above the keys' own priorities:
        /// the highest precedence wins, then the highest declared priority, then the highest status.
        /// </summary>
        /// <exception cref="ArgumentException"><paramref name="candidates"/> is empty.</exception>
        public static int SelectStatus(
            IReadOnlyList<(ValidationMessage Message, int Status)> candidates,
            Func<ValidationMessage, int> precedence)
            => SelectCandidate(candidates, precedence).Status;

        /// <summary>
        /// Applies the rule to <paramref name="candidates"/> and returns the winning candidate, so a caller learns
        /// which message decided the status as well as the status: the ASP.NET Core package takes the problem
        /// <c>code</c> and the response headers from it.
        /// </summary>
        /// <exception cref="ArgumentException"><paramref name="candidates"/> is empty.</exception>
        public static (ValidationMessage Message, int Status) SelectCandidate(IReadOnlyList<(ValidationMessage Message, int Status)> candidates)
            => SelectCandidate(candidates, NoPrecedence);

        /// <summary>
        /// Applies the rule with a <paramref name="precedence"/>, as
        /// <see cref="SelectStatus(IReadOnlyList{ValueTuple{ValidationMessage, int}}, Func{ValidationMessage, int})"/> does,
        /// and returns the winning candidate. Among candidates that tie on all three ranks the first wins.
        /// </summary>
        /// <exception cref="ArgumentException"><paramref name="candidates"/> is empty.</exception>
        public static (ValidationMessage Message, int Status) SelectCandidate(
            IReadOnlyList<(ValidationMessage Message, int Status)> candidates,
            Func<ValidationMessage, int> precedence)
        {
            if (candidates == null) throw new ArgumentNullException(nameof(candidates));
            if (precedence == null) throw new ArgumentNullException(nameof(precedence));
            if (candidates.Count == 0)
                throw new ArgumentException("A status is selected from at least one candidate.", nameof(candidates));

            var best = 0;
            var bestRank = (Precedence: 0, Priority: 0, Status: 0);
            for (var i = 0; i < candidates.Count; i++)
            {
                var (message, status) = candidates[i];
                if (message == null)
                    throw new ArgumentException("Every candidate carries its message.", nameof(candidates));

                var rank = (precedence(message), message.KeyDefinition.GetHttpStatusPriority() ?? 0, status);
                if (i > 0 && rank.CompareTo(bestRank) <= 0) continue;
                best = i;
                bestRank = rank;
            }

            return candidates[best];
        }
    }
}
