using System;
using System.Collections.Generic;

namespace JV.ResultUtilities.Extensions
{
    public static class ResultTransformationExtensions
    {
        extension<TValue>(Result<TValue> result)
        {
            /// <summary>
            /// Maps successful results to different types
            /// </summary>
            public Result<TResult> Map<TResult>(Func<TValue, TResult> mapper)
            {
                return result.IsSuccessful
                    ? Result.Ok(mapper(result.Value))
                    : Result.Fail<TResult>(result);
            }

            /// <summary>
            /// Bind/FlatMap for chaining operations that return Results
            /// </summary>
            public Result<TResult> Bind<TResult>(Func<TValue, Result<TResult>> binder)
            {
                return result.IsSuccessful
                    ? binder(result.Value)
                    : Result.Fail<TResult>(result);
            }

            /// <summary>
            /// Match pattern for handling both success and failure cases
            /// </summary>
            public TResult Match<TResult>(
                Func<TValue, TResult> onSuccess,
                Func<IEnumerable<ValidationMessage.ValidationMessage>, TResult> onFailure)
            {
                return result.IsSuccessful
                    ? onSuccess(result.Value)
                    : onFailure(result.ValidationMessages);
            }
        }

        // Kept as a classic extension method: compiled from an extension block, its implementation
        // method would mark TResult nullable-oblivious in metadata instead of unconstrained, unlike the
        // source (the same emit defect as dotnet/roslyn#79896). The extension form is unaffected.
        /// <summary>
        /// Match pattern for non-generic Result
        /// </summary>
        public static TResult Match<TResult>(
            this Result result,
            Func<TResult> onSuccess,
            Func<IEnumerable<ValidationMessage.ValidationMessage>, TResult> onFailure)
        {
            return result.IsSuccessful
                ? onSuccess()
                : onFailure(result.ValidationMessages);
        }
    }
}