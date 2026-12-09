using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JV.ResultUtilities.Exceptions;
using JV.ResultUtilities.ValidationMessage;

namespace JV.ResultUtilities.Extensions
{
    public static class ResultExtensions
    {
        extension(Result result)
        {
            public void ThrowIfFailure()
            {
                if (result.IsFailure)
                    throw new ResultException(result);
            }

            /// <summary>
            /// Executes the next result when the previous result was successful
            /// </summary>
            /// <param name="nextResult"></param>
            /// <returns></returns>
            public Result OnSuccess(Func<Result> nextResult)
            {
                if (result.IsFailure)
                    return result;

                return nextResult();
            }
        }

        // A block of its own only to keep the type parameter name TValue this method has always had;
        // the other Result<T> members below use T.
        extension<TValue>(Result<TValue> result)
        {
            public void ThrowIfFailure()
            {
                if (result.IsFailure)
                    throw new ResultException(result.ValidationMessages);
            }
        }

        // Its own block so the receiver reads as what these members require: a failed result.
        extension(ResultType failure)
        {
            /// <summary>
            /// The <see cref="ResultException"/> carrying this failure's messages, for
            /// <c>throw failure.ToException();</c>: a <c>throw</c> statement ends the method, so the compiler
            /// needs no dead <c>return</c> after it. Defined on <see cref="ResultType"/> so one overload serves
            /// both <see cref="Result"/> and <see cref="Result{TValue}"/>.
            /// Throws <see cref="InvalidOperationException"/> when <paramref name="failure"/> is successful.
            /// </summary>
            public ResultException ToException()
            {
                if (failure == null) throw new ArgumentNullException(nameof(failure));
                if (failure.IsSuccessful)
                    throw new InvalidOperationException(
                        "Only a failed result can be thrown; a successful result has no messages to throw. Check IsFailure first, or use ThrowIfFailure.");

                return new ResultException(failure.ValidationMessages);
            }

            /// <summary>
            /// Throws the <see cref="ResultException"/> from <see cref="ToException"/>; never returns. Marked
            /// <see cref="DoesNotReturnAttribute"/>, so nullable analysis treats the code after it as
            /// unreachable (<c>if (name is null) failure.Throw(); return name.Length;</c> does not warn).
            /// The C# compiler's reachability and definite-assignment rules ignore the attribute, so end a
            /// non-void method with <c>throw failure.ToException();</c> instead.
            /// A successful <paramref name="failure"/> throws <see cref="InvalidOperationException"/>, as
            /// <see cref="ToException"/> does: the method never returns, whatever it is given. Use
            /// <c>ThrowIfFailure</c> to throw only on failure.
            /// </summary>
            [DoesNotReturn]
            public void Throw() => throw failure.ToException();
        }

        // Classic for the same reason as Ensure (dotnet/roslyn#79896): from an extension block, TExtensions would
        // read as 'notnull' in metadata. Defined on ResultType, so it serves Result and Result<T> alike.
        /// <summary>
        /// Throws a <see cref="ResultException"/> whose <see cref="ResultException.Extensions"/> are the public
        /// properties of <paramref name="extensions"/> when the result failed:
        /// <c>check.ThrowIfFailure(new { readiness });</c> puts <c>readiness</c> in the problem body. A
        /// dictionary of <see cref="string"/> to <see cref="object"/> is copied entry by entry instead.
        /// The properties are read from <typeparamref name="TExtensions"/>, which the trimmer keeps, so the
        /// call is safe in a trimmed or Native AOT app; pass the anonymous object where its static type is
        /// known. Nothing is read on success.
        /// </summary>
        /// <exception cref="ArgumentException">
        /// <paramref name="extensions"/> is another collection or a string, or a name is one of
        /// <see cref="ResultException.ReservedExtensionNames"/>.
        /// </exception>
        public static void ThrowIfFailure<[DynamicallyAccessedMembers(TrimAnnotations.ParameterProperties)] TExtensions>(
            this ResultType result, TExtensions extensions)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (result.IsFailure)
                throw new ResultException(result.ValidationMessages, ExtensionsOf(extensions));
        }

        // Its own block: the dictionary overload serves Result and Result<T> alike, and only throws on failure.
        extension(ResultType result)
        {
            /// <summary>
            /// Throws a <see cref="ResultException"/> carrying <paramref name="extensions"/> when the result failed.
            /// </summary>
            /// <exception cref="ArgumentException">A name is one of <see cref="ResultException.ReservedExtensionNames"/>.</exception>
            public void ThrowIfFailure(IReadOnlyDictionary<string, object?> extensions)
            {
                if (result == null) throw new ArgumentNullException(nameof(result));
                if (extensions == null) throw new ArgumentNullException(nameof(extensions));
                if (result.IsFailure)
                    throw new ResultException(result.ValidationMessages, extensions);
            }
        }

        /// <summary>
        /// The extensions <paramref name="extensions"/> names: a string-keyed dictionary entry by entry, otherwise
        /// the public properties of <typeparamref name="TExtensions"/>, read as message parameters are.
        /// </summary>
        private static IReadOnlyDictionary<string, object?> ExtensionsOf<[DynamicallyAccessedMembers(TrimAnnotations.ParameterProperties)] TExtensions>(
            TExtensions extensions)
        {
            if (extensions == null) throw new ArgumentNullException(nameof(extensions));
            if (extensions is IEnumerable<KeyValuePair<string, object?>> entries)
                return entries.ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
            if (extensions is System.Collections.IEnumerable)
                throw new ArgumentException(
                    "Pass the extensions as an anonymous object (new { readiness }) or an IReadOnlyDictionary<string, object?>, not a collection or a string.",
                    nameof(extensions));

            return ParameterSnapshot.Of(extensions).ReadProperties() ?? new Dictionary<string, object?>();
        }

        extension(ResultType result)
        {
            /// <summary>
            /// True when the result failed and at least one of its messages carries <paramref name="key"/>.
            /// Compares on <see cref="ValidationKeyDefinition.Key"/>, so two definitions created for the same
            /// key string match even when they are different instances. Defined on <see cref="ResultType"/>
            /// so one overload serves both <see cref="Result"/> and <see cref="Result{TValue}"/>.
            /// </summary>
            public bool HasError(ValidationKeyDefinition key)
            {
                if (key == null) throw new ArgumentNullException(nameof(key));
                return result.HasError(key.Key);
            }

            /// <summary>
            /// True when the result failed and at least one of its messages has exactly this key string.
            /// </summary>
            public bool HasError(string key)
            {
                if (key == null) throw new ArgumentNullException(nameof(key));
                return result.IsFailure && result.ValidationMessages.Any(m => KeyOf(m) == key);
            }

            /// <summary>
            /// True when the result failed and at least one message key starts with <paramref name="keyPrefix"/>,
            /// e.g. <c>"Backtest."</c> to ask "did anything about the backtest fail". Ordinal comparison.
            /// </summary>
            public bool HasErrorWithPrefix(string keyPrefix)
            {
                if (keyPrefix == null) throw new ArgumentNullException(nameof(keyPrefix));
                return result.IsFailure &&
                       result.ValidationMessages.Any(m => KeyOf(m).StartsWith(keyPrefix, StringComparison.Ordinal));
            }

            /// <summary>
            /// The messages of this result that carry <paramref name="key"/>; empty on success or when none match.
            /// </summary>
            public IEnumerable<ValidationMessage.ValidationMessage> MessagesFor(ValidationKeyDefinition key)
            {
                if (key == null) throw new ArgumentNullException(nameof(key));
                return result.ValidationMessages.Where(m => KeyOf(m) == key.Key);
            }
        }

        /// <summary>The key a message matches on: its definition's key, else its translation key.</summary>
        internal static string KeyOf(ValidationMessage.ValidationMessage message)
            => message.KeyDefinition?.Key ?? message.TranslationKey;

        extension(IEnumerable<Result> results)
        {
            /// <summary>
            /// Combines multiple results into one result carrying every message, in order.
            /// Runs in one pass and builds a single result, however many inputs there are.
            /// </summary>
            public Result MergeResults()
                => Result.Create(results.SelectMany(result => result.ValidationMessages));

            /// <summary>
            /// Loops over results and executes the next result when the previous result was successful
            /// </summary>
            /// <returns></returns>
            public Result OnSuccess()
            {
                var previousResult = Result.Ok();

                foreach (var result in results)
                {
                    previousResult = previousResult.OnSuccess(() => result);

                    if (previousResult.IsFailure)
                        return previousResult;
                }

                return previousResult;
            }
        }

        extension<T>(IEnumerable<Result<T>> results)
        {
            /// <summary>
            /// Combines multiple results into a result containing all values, in order. Fails with every
            /// message from every failed input when any input failed. Runs in one pass.
            /// </summary>
            public Result<IEnumerable<T>> MergeResults()
            {
                ArgumentNullException.ThrowIfNull(results);
                var merger = new ValueMerger<T>();
                foreach (var result in results)
                    merger.Add(result);

                return merger.ToResult();
            }
        }

        extension(IEnumerable<Task<Result>> resultTasks)
        {
            /// <summary>
            /// Awaits each task in order and combines the results into one result carrying every message.
            /// </summary>
            public async Task<Result> MergeResults()
            {
                var messages = new List<ValidationMessage.ValidationMessage>();
                foreach (var resultTask in resultTasks)
                    messages.AddRange((await resultTask).ValidationMessages);

                return Result.Create(messages);
            }
        }

        extension<T>(IEnumerable<Task<Result<T>>> results)
        {
            /// <summary>
            /// Awaits each task in order and combines the results into a result containing all values.
            /// Fails with every message from every failed input when any input failed.
            /// </summary>
            public async Task<Result<IEnumerable<T>>> MergeResults()
            {
                var merger = new ValueMerger<T>();
                foreach (var result in results)
                    merger.Add(await result);

                return merger.ToResult();
            }
        }

        /// <summary>
        /// Collects values and messages in one pass, so merging costs time linear in the number of
        /// results and messages. Stops keeping values once a failure makes them unreachable.
        /// </summary>
        private sealed class ValueMerger<T>
        {
            private readonly List<T> _values = [];
            private readonly List<ValidationMessage.ValidationMessage> _messages = [];

            public void Add(Result<T> result)
            {
                if (result.IsFailure)
                {
                    _messages.AddRange(result.ValidationMessages);
                    return;
                }

                if (_messages.Count == 0)
                    _values.Add(result.Value);
            }

            public Result<IEnumerable<T>> ToResult()
            {
                if (_messages.Count > 0)
                    return Result.Create<IEnumerable<T>>(default!, _messages);

                return Result.Ok<IEnumerable<T>>(_values.AsReadOnly());
            }
        }

        // Kept as a classic extension method: compiled from an extension block, its static form
        // (ResultExtensions.Ensure(...)) would carry a bogus 'notnull' constraint on T in metadata and warn
        // CS8714 for a nullable type argument (dotnet/roslyn#79896). The extension form is unaffected.
        public static Result<T> Ensure<T>(this Result<T> result,
            Func<T, bool> predicate,
            ValidationKeyDefinition errorKey,
            params object[] parameters)
        {
            if (result.IsFailure) return result;

            return predicate(result.Value)
                ? result
                : Result.Error(errorKey, parameters);
        }

        // Classic for the same reason as Ensure (dotnet/roslyn#79896).
        [Obsolete("Use Ensure instead. Filter is an alias for Ensure and will be removed in a future version.")]
        public static Result<T> Filter<T>(this Result<T> result,
            Func<T, bool> predicate,
            ValidationKeyDefinition errorKey,
            params object[] parameters)
        {
            return result.Ensure(predicate, errorKey, parameters);
        }

        // Classic for the same reason as Ensure (dotnet/roslyn#79896).
        /// <summary>
        /// Merges a typed result with a collection of non-generic results, combining all validation messages.
        /// </summary>
        public static Result<T> MergeResults<T>(this Result<T> result, IEnumerable<Result> results)
        {
            return result.Merge(results.ToArray());
        }

        extension<T>(Result<T> result)
        {
            public Result<T> Do(Action<T> action)
            {
                if (result.IsSuccessful)
                    action(result.Value);
                return result;
            }

            public Task<Result<T>> DoAsync(Func<T, Task> action)
                => DoCoreAsync(ResultSource.Ready(result), static (value, act, _) => act(value), action,
                    CancellationToken.None);

            /// <summary>
            /// Runs <paramref name="action"/> with <paramref name="cancellationToken"/> when the result succeeded.
            /// Throws <see cref="OperationCanceledException"/> instead of running it once the token is cancelled.
            /// </summary>
            public Task<Result<T>> DoAsync(Func<T, CancellationToken, Task> action,
                CancellationToken cancellationToken)
                => DoCoreAsync(ResultSource.Ready(result), static (value, act, ct) => act(value, ct), action,
                    cancellationToken);
        }

        extension<T>(Task<Result<T>> resultTask)
        {
            public Task<Result<T>> DoAsync(Func<T, Task> action)
                => DoCoreAsync(ResultSource.Pending(resultTask), static (value, act, _) => act(value), action,
                    CancellationToken.None);

            public Task<Result<T>> DoAsync(Func<T, CancellationToken, Task> action,
                CancellationToken cancellationToken)
                => DoCoreAsync(ResultSource.Pending(resultTask), static (value, act, ct) => act(value, ct), action,
                    cancellationToken);

            public async Task<Result<T>> Do(Action<T> action)
            {
                var result = await resultTask;
                if (result.IsSuccessful)
                    action(result.Value);
                return result;
            }
        }

        /// <summary>
        /// The one implementation of every DoAsync overload: <paramref name="invoke"/> calls the caller's
        /// <paramref name="action"/> with or without the token, so no overload allocates a closure or runs a
        /// second state machine.
        /// </summary>
        private static async Task<Result<T>> DoCoreAsync<T, TAction>(
            ResultSource<Result<T>> source,
            Func<T, TAction, CancellationToken, Task> invoke,
            TAction action,
            CancellationToken cancellationToken)
        {
            var result = source.IsPending ? await source.Pending : source.Ready;
            if (result.IsFailure)
                return result;

            cancellationToken.ThrowIfCancellationRequested();
            await invoke(result.Value, action, cancellationToken);
            return result;
        }
    }
}