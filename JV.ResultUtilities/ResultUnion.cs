using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace JV.ResultUtilities
{
    /// <summary>
    /// A C# 15 union view of a <see cref="Result{TValue}"/>: either its value, of type <typeparamref name="T"/>, or
    /// a <see cref="ResultFailure"/>. Get one from <c>result.AsUnion()</c> and switch over it; the compiler checks that
    /// both cases are handled, and neither arm can read a value that is not there:
    /// <code>
    /// var text = result.AsUnion() switch
    /// {
    ///     User u =&gt; u.Name,
    ///     ResultFailure f =&gt; f.Messages[0].TranslationKey,
    /// };
    /// </code>
    /// </summary>
    /// <remarks>
    /// <para>
    /// A hand-written custom union rather than a <c>union</c> declaration, which would box a value-type
    /// <typeparamref name="T"/> into an <c>object?</c>. The struct stores the value as <typeparamref name="T"/>, and
    /// pattern matching goes through <see cref="TryGetValue(out T)"/>, <see cref="TryGetValue(out ResultFailure)"/> and
    /// <see cref="HasValue"/>, so matching a <c>Result&lt;int&gt;</c> allocates nothing.
    /// </para>
    /// <para>
    /// The cases are types, not tags. A successful result whose value is <see langword="null"/> matches the
    /// <c>null</c> pattern, not the <typeparamref name="T"/> pattern; the compiler asks for that arm (CS8655)
    /// whenever <typeparamref name="T"/> may be null, including an unconstrained generic <typeparamref name="T"/>.
    /// When a <see cref="ResultFailure"/> converts to <typeparamref name="T"/> (<c>Result&lt;ResultFailure&gt;</c>,
    /// <c>Result&lt;object&gt;</c>), both outcomes match the <c>ResultFailure</c> pattern and the view cannot tell them
    /// apart; check <see cref="ResultType.IsSuccessful"/> or use <c>Match</c> for those.
    /// <c>default(ResultUnion&lt;T&gt;)</c> matches only <c>null</c>.
    /// </para>
    /// </remarks>
    [Union]
    public readonly struct ResultUnion<T> : ResultUnion<T>.IUnionMembers
    {
        // True when a ResultFailure converts to T (T is ResultFailure, object, ValueType). Then a T may hold a
        // ResultFailure and a ResultFailure is a T, so each TryGetValue must answer for both outcomes to agree
        // with Value.
        private static readonly bool FailureIsT = typeof(T).IsAssignableFrom(typeof(ResultFailure));

        // False for a non-nullable value type, which then skips the null test: in unoptimized (Tier-0, Debug)
        // code `_value is not null` boxes the value, and matching a Result<int> must allocate nothing.
        private static readonly bool ValueCanBeNull = default(T) is null;

        private readonly T _value;
        private readonly ResultFailure _failure;
        private readonly Outcome _outcome;

        private ResultUnion(T value)
        {
            _value = value;
            _outcome = Outcome.Success;
        }

        private ResultUnion(ResultFailure failure)
        {
            _value = default!;
            _failure = failure;
            _outcome = Outcome.Failed;
        }

        /// <summary>The union members the compiler uses for conversions and pattern matching.</summary>
        public interface IUnionMembers
        {
            /// <summary>The success case: <typeparamref name="T"/> is a case type.</summary>
            static ResultUnion<T> Create(T value) => new(value);

            /// <summary>The failure case: <see cref="JV.ResultUtilities.ResultFailure"/> is a case type.</summary>
            static ResultUnion<T> Create(ResultFailure value) => new(value);

            /// <summary>The contents as an object; boxes a value-type <typeparamref name="T"/>.</summary>
            object? Value { get; }

            /// <summary>True when the contents are not null.</summary>
            bool HasValue { get; }

            /// <summary>The contents when they are a non-null <typeparamref name="T"/>.</summary>
            bool TryGetValue([MaybeNullWhen(false)] out T value);

            /// <summary>The contents when they are a <see cref="JV.ResultUtilities.ResultFailure"/>.</summary>
            bool TryGetValue(out ResultFailure value);
        }

        internal static ResultUnion<T> From(Result<T> result)
        {
            if (result.IsFailure)
                return new ResultUnion<T>(new ResultFailure(result.ValidationMessages));

            return new ResultUnion<T>(result.UnsafeValue);
        }

        // Explicit so that view.Value does not box by accident or read like Result<T>.Value; patterns never use it.
        object? IUnionMembers.Value => _outcome switch
        {
            Outcome.Success => _value,
            Outcome.Failed => _failure,
            _ => null,
        };

        /// <summary>
        /// True for a failure and for a success whose value is not null; false for a null success value and for
        /// <c>default</c>. The compiler calls it for the <c>null</c> pattern.
        /// </summary>
        public bool HasValue => _outcome switch
        {
            Outcome.Success => SuccessValueIsPresent,
            Outcome.Failed => true,
            _ => false,
        };

        /// <summary>
        /// Gets the value of a successful result when it is not null. The compiler calls it for a
        /// <typeparamref name="T"/> type or declaration pattern, without boxing.
        /// </summary>
        public bool TryGetValue([MaybeNullWhen(false)] out T value)
        {
            if (_outcome == Outcome.Success)
            {
                value = _value;
                return SuccessValueIsPresent;
            }

            if (_outcome == Outcome.Failed && FailureIsT)
            {
                value = (T)(object)_failure;
                return true;
            }

            value = default;
            return false;
        }

        /// <summary>
        /// Gets the messages of a failed result. The compiler calls it for a <c>ResultFailure</c> type or declaration
        /// pattern.
        /// </summary>
        public bool TryGetValue(out ResultFailure value)
        {
            if (_outcome == Outcome.Failed)
            {
                value = _failure;
                return true;
            }

            if (_outcome == Outcome.Success && FailureIsT && _value is ResultFailure failure)
            {
                value = failure;
                return true;
            }

            value = default;
            return false;
        }

        private bool SuccessValueIsPresent => !ValueCanBeNull || _value is not null;

        private enum Outcome : byte
        {
            Empty,
            Success,
            Failed,
        }
    }
}
