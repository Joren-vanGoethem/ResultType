using System;

namespace JV.ResultUtilities.Extensions
{
    public static class ResultUnionExtensions
    {
        // Kept as a classic extension method: compiled from an extension block, its static form
        // (ResultUnionExtensions.AsUnion(...)) would carry a bogus nullability byte on T in metadata
        // (dotnet/roslyn#79896), as Ensure would. The extension form is unaffected.
        /// <summary>
        /// Views the result as a C# 15 union of <typeparamref name="T"/> or <see cref="ResultFailure"/>, for an
        /// exhaustive <c>switch</c> with no discard arm: <c>result.AsUnion() switch { int i =&gt; …, ResultFailure f =&gt; … }</c>.
        /// The view is a struct and copies nothing; the result itself is unchanged. See
        /// <see cref="ResultUnion{T}"/> for how a null value and a <typeparamref name="T"/> that a
        /// <see cref="ResultFailure"/> converts to behave.
        /// </summary>
        public static ResultUnion<T> AsUnion<T>(this Result<T> result)
        {
            ArgumentNullException.ThrowIfNull(result);
            return ResultUnion<T>.From(result);
        }
    }
}
