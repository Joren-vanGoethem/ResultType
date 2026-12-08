using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JV.ResultUtilities.Exceptions;
using JV.ResultUtilities.ValidationMessage;

namespace JV.ResultUtilities.Extensions
{
    public static class ResultExtensions
    {
        public static void ThrowIfFailure(this Result result)
        {
            if (result.IsFailure)
                throw new ResultException(result);
        }

        public static void ThrowIfFailure<TValue>(this Result<TValue> result)
        {
            if (result.IsFailure)
                throw new ResultException(result.ValidationMessages);
        }

        /// <summary>
        /// True when the result failed and at least one of its messages carries <paramref name="key"/>.
        /// Compares on <see cref="ValidationKeyDefinition.Key"/>, so two definitions created for the same
        /// key string match even when they are different instances. Defined on <see cref="ResultType"/>
        /// so one overload serves both <see cref="Result"/> and <see cref="Result{TValue}"/>.
        /// </summary>
        public static bool HasError(this ResultType result, ValidationKeyDefinition key)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            return result.HasError(key.Key);
        }

        /// <summary>
        /// True when the result failed and at least one of its messages has exactly this key string.
        /// </summary>
        public static bool HasError(this ResultType result, string key)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            return result.IsFailure && result.ValidationMessages.Any(m => KeyOf(m) == key);
        }

        /// <summary>
        /// True when the result failed and at least one message key starts with <paramref name="keyPrefix"/>,
        /// e.g. <c>"Backtest."</c> to ask "did anything about the backtest fail". Ordinal comparison.
        /// </summary>
        public static bool HasErrorWithPrefix(this ResultType result, string keyPrefix)
        {
            if (keyPrefix == null) throw new ArgumentNullException(nameof(keyPrefix));
            return result.IsFailure &&
                   result.ValidationMessages.Any(m => KeyOf(m).StartsWith(keyPrefix, StringComparison.Ordinal));
        }

        /// <summary>
        /// The messages of this result that carry <paramref name="key"/>; empty on success or when none match.
        /// </summary>
        public static IEnumerable<ValidationMessage.ValidationMessage> MessagesFor(this ResultType result,
            ValidationKeyDefinition key)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            return result.ValidationMessages.Where(m => KeyOf(m) == key.Key);
        }

        private static string KeyOf(ValidationMessage.ValidationMessage message)
            => message.KeyDefinition?.Key ?? message.TranslationKey;
        
        /// <summary>
        /// Combines multiple results into one result carrying every message, in order.
        /// Runs in one pass and builds a single result, however many inputs there are.
        /// </summary>
        public static Result MergeResults(this IEnumerable<Result> results)
            => Result.Create(results.SelectMany(result => result.ValidationMessages));

        /// <summary>
        /// Combines multiple results into a result containing all values, in order. Fails with every
        /// message from every failed input when any input failed. Runs in one pass.
        /// </summary>
        public static Result<IEnumerable<T>> MergeResults<T>(this IEnumerable<Result<T>> results)
        {
            ArgumentNullException.ThrowIfNull(results);
            var merger = new ValueMerger<T>();
            foreach (var result in results)
                merger.Add(result);

            return merger.ToResult();
        }

        /// <summary>
        /// Awaits each task in order and combines the results into one result carrying every message.
        /// </summary>
        public static async Task<Result> MergeResults(this IEnumerable<Task<Result>> resultTasks)
        {
            var messages = new List<ValidationMessage.ValidationMessage>();
            foreach (var resultTask in resultTasks)
                messages.AddRange((await resultTask).ValidationMessages);

            return Result.Create(messages);
        }

        /// <summary>
        /// Executes the next result when the previous result was successful
        /// </summary>
        /// <param name="result"></param>
        /// <param name="nextResult"></param>
        /// <returns></returns>
        public static Result OnSuccess(this Result result, Func<Result> nextResult)
        {
            if (result.IsFailure)
                return result;

            return nextResult();
        }

        /// <summary>
        /// Loops over results and executes the next result when the previous result was successful
        /// </summary>
        /// <param name="results"></param>
        /// <returns></returns>
        public static Result OnSuccess(this IEnumerable<Result> results)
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

        /// <summary>
        /// Awaits each task in order and combines the results into a result containing all values.
        /// Fails with every message from every failed input when any input failed.
        /// </summary>
        public static async Task<Result<IEnumerable<T>>> MergeResults<T>(this IEnumerable<Task<Result<T>>> results)
        {
            var merger = new ValueMerger<T>();
            foreach (var result in results)
                merger.Add(await result);

            return merger.ToResult();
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

        [Obsolete("Use Ensure instead. Filter is an alias for Ensure and will be removed in a future version.")]
        public static Result<T> Filter<T>(this Result<T> result,
            Func<T, bool> predicate,
            ValidationKeyDefinition errorKey,
            params object[] parameters)
        {
            return result.Ensure(predicate, errorKey, parameters);
        }

        public static Result<T> Do<T>(this Result<T> result, Action<T> action)
        {
            if (result.IsSuccessful)
                action(result.Value);
            return result;
        }

        public static Task<Result<T>> DoAsync<T>(this Result<T> result, Func<T, Task> action)
            => result.DoAsync((value, _) => action(value), CancellationToken.None);

        /// <summary>
        /// Runs <paramref name="action"/> with <paramref name="cancellationToken"/> when the result succeeded.
        /// Throws <see cref="OperationCanceledException"/> instead of running it once the token is cancelled.
        /// </summary>
        public static async Task<Result<T>> DoAsync<T>(this Result<T> result, Func<T, CancellationToken, Task> action,
            CancellationToken cancellationToken)
        {
            if (result.IsFailure)
                return result;

            cancellationToken.ThrowIfCancellationRequested();
            await action(result.Value, cancellationToken);
            return result;
        }

        public static Task<Result<T>> DoAsync<T>(this Task<Result<T>> resultTask, Func<T, Task> action)
            => resultTask.DoAsync((value, _) => action(value), CancellationToken.None);

        public static async Task<Result<T>> DoAsync<T>(this Task<Result<T>> resultTask,
            Func<T, CancellationToken, Task> action, CancellationToken cancellationToken)
            => await (await resultTask).DoAsync(action, cancellationToken);

        public static async Task<Result<T>> Do<T>(this Task<Result<T>> resultTask, Action<T> action)
        {
            var result = await resultTask;
            if (result.IsSuccessful)
                action(result.Value);
            return result;
        }

        /// <summary>
        /// Merges a typed result with a collection of non-generic results, combining all validation messages.
        /// </summary>
        public static Result<T> MergeResults<T>(this Result<T> result, IEnumerable<Result> results)
        {
            return result.Merge(results.ToArray());
        }
    }
}