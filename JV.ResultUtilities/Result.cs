using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using JV.ResultUtilities.ValidationMessage;
using JV.ResultUtilities.Extensions;

namespace JV.ResultUtilities
{
    public class Result<TValue> : ResultType<TValue>
    {
        /// <summary>
        /// Gets the value of a successful result.
        /// Throws <see cref="InvalidOperationException"/> if the result is a failure.
        /// JSON serialization does not call it: a failed result writes <c>Value</c> as <c>default(TValue)</c>.
        /// </summary>
        [JsonIgnore]
        public new TValue Value
        {
            get
            {
                if (IsFailure)
                    throw new InvalidOperationException(
                        "Cannot access Value on a failed result. Check IsSuccessful before accessing Value, or use Match/Map/Bind.");
                return _value;
            }
        }

        /// <summary>
        /// Gets the value without throwing on failure. For internal use only.
        /// </summary>
        internal TValue UnsafeValue => _value;

        private Result(TValue value, IEnumerable<ValidationMessage.ValidationMessage> validationMessages)
            : base(value)
        {
            SetValidationMessages(validationMessages);
        }

        public static Result<TValue> Create(TValue value)
            => new Result<TValue>(value, []);

        public static Result<TValue> Create(TValue value, IEnumerable<ValidationMessage.ValidationMessage> validationMessages)
            => new Result<TValue>(value, validationMessages);

        /// <summary>Creates a failed result with <paramref name="validationKey"/> and no parameters.</summary>
        public static Result<TValue> Error(ValidationKeyDefinition validationKey)
            => Failure(ValidationMessage.ValidationMessage.Create(validationKey));

        /// <summary>Creates a failed result from positional parameters. Safe in a trimmed or Native AOT app.</summary>
        public static Result<TValue> Error(ValidationKeyDefinition validationKey, params object?[]? parameters)
            => Failure(ValidationMessage.ValidationMessage.Create(validationKey, parameters));

        /// <summary>
        /// Creates a failed result from parameters whose static type is known: a single value, an anonymous
        /// object, a dictionary. <c>Result&lt;User&gt;.Error(NotFound, id)</c> infers <typeparamref name="TArgs"/>,
        /// which <c>Result.Error&lt;User&gt;(NotFound, id)</c> cannot, so this is the trim-safe spelling of that call;
        /// see <see cref="ValidationMessage.ValidationMessage.Create{TArgs}"/>.
        /// </summary>
        public static Result<TValue> Error<[DynamicallyAccessedMembers(TrimAnnotations.ParameterProperties)] TArgs>(
            ValidationKeyDefinition validationKey, TArgs parameters)
            => Failure(ValidationMessage.ValidationMessage.Create(validationKey, parameters));

        private static Result<TValue> Failure(ValidationMessage.ValidationMessage message)
            => new(default!, [message]);

        public Result<TValue> Merge(params Result[] results)
        {
            return new Result<TValue>(_value, ValidationMessages.Concat(results.SelectMany(r => r.ValidationMessages)));
        }

        public void Deconstruct(out bool isSuccessful, out IEnumerable<ValidationMessage.ValidationMessage> messages, out TValue value)
        {
            isSuccessful = IsSuccessful;
            messages = ValidationMessages;
            value = _value;
        }

        public void Deconstruct(out Result validationResult, out TValue value)
        {
            validationResult = Result.Create(ValidationMessages);
            value = _value;
        }

        public Result<TValue> Merge(Result<TValue> result)
        {
            return new Result<TValue>(result._value, ValidationMessages.Concat(result.ValidationMessages));
        }

        /// <summary>
        /// Casts a failed result to a different value type, forwarding all validation messages.
        /// Throws <see cref="InvalidOperationException"/> if the result is successful.
        /// </summary>
        public Result<TResult> Cast<TResult>()
        {
            if (IsSuccessful)
                throw new InvalidOperationException(
                    "Cannot cast a successful result to a different type. Use Map instead.");

            return Result.Create<TResult>(default!, ValidationMessages);
        }

        public static implicit operator Result<TValue>(Result result)
        {
            if (result.IsSuccessful)
                throw new NotSupportedException(
                    "Cannot implicitly convert empty result to successful result with value.");

            // value is null here, converted from error result, exclamation mark to supress warning
            return new Result<TValue>(default!, result.ValidationMessages);
        }

        public static implicit operator Result<TValue>(TValue value) => Result.Ok(value);
        public static implicit operator Result<TValue>(ValidationMessage.ValidationMessage error) => Result.Error(error);
        public static implicit operator Result<TValue>(ValidationMessage.ValidationMessage[] errors) =>
            Result.Create<TValue>(default!, errors);
    }

    public class Result : ResultType
    {
        private Result(IEnumerable<ValidationMessage.ValidationMessage> validationMessages)
        {
            SetValidationMessages(validationMessages);
        }

        private Result(ValidationMessage.ValidationMessage validationMessage)
        {
            SetValidationMessages([validationMessage]);
        }

        /// <summary>
        /// Combines two results into one result
        /// </summary>
        public Result Merge(Result result)
        {
            return new Result(ValidationMessages.Concat(result.ValidationMessages));
        }

        public void Deconstruct(out bool isSuccessful, out IEnumerable<ValidationMessage.ValidationMessage> messages)
        {
            isSuccessful = IsSuccessful;
            messages = ValidationMessages;
        }

        public static Result Create(IEnumerable<ValidationMessage.ValidationMessage> validationMessages) =>
            new(validationMessages);

        public static Result<TValue> Create<TValue>(TValue value, IEnumerable<ValidationMessage.ValidationMessage> validationMessages) =>
            Result<TValue>.Create(value, validationMessages);


        public static Result Ok() => new(Enumerable.Empty<ValidationMessage.ValidationMessage>());

        public static Result<TValue> Ok<TValue>(TValue value) => Result<TValue>.Create(value);

        public static Result Error(ValidationKeyDefinition validationKey, object?[]? parameters)
            => new(ValidationMessage.ValidationMessage.Create(validationKey, parameters));

        /// <summary>
        /// Creates a failed Result from a parameter typed as <see cref="object"/>. A call with an anonymous object
        /// binds to <see cref="Error{TArgs}(ValidationKeyDefinition, TArgs)"/> instead.
        /// </summary>
        [RequiresUnreferencedCode(TrimAnnotations.ObjectParameters)]
        public static Result Error(ValidationKeyDefinition validationKey, object? parameter)
            => new(ValidationMessage.ValidationMessage.Create(validationKey, parameter));

        /// <summary>
        /// Creates a failed Result from parameters whose static type is known, such as an anonymous object.
        /// Safe in a trimmed or Native AOT app; see <see cref="ValidationMessage.ValidationMessage.Create{TArgs}"/>.
        /// The result converts implicitly to <see cref="Result{TValue}"/>, so <c>return Result.Error(key, new { id });</c>
        /// works in a method that returns <c>Result&lt;User&gt;</c>.
        /// </summary>
        public static Result Error<[DynamicallyAccessedMembers(TrimAnnotations.ParameterProperties)] TArgs>(
            ValidationKeyDefinition validationKey, TArgs parameters)
            => new(ValidationMessage.ValidationMessage.Create(validationKey, parameters));

        public static Result Error(ValidationKeyDefinition validationKey)
            => new(ValidationMessage.ValidationMessage.Create(validationKey));

        public static Result Error(Result result)
            => new Result(result.ValidationMessages);

        /// <summary>
        /// Re-types a failed result as <see cref="Result{T}"/>, forwarding its messages. This is the explicit
        /// spelling of the implicit <c>Result</c> → <c>Result&lt;T&gt;</c> conversion: prefer it in
        /// <c>if (check.IsFailure) return Result.Fail&lt;Foo&gt;(check);</c>, where the intent is visible and a
        /// refactor that drops the guard fails to compile instead of throwing at runtime.
        /// Throws <see cref="InvalidOperationException"/> when <paramref name="failure"/> is successful.
        /// </summary>
        public static Result<T> Fail<T>(ResultType failure)
        {
            if (failure == null) throw new ArgumentNullException(nameof(failure));
            if (failure.IsSuccessful)
                throw new InvalidOperationException(
                    "Result.Fail<T> requires a failed result; a successful Result carries no value to lift into Result<T>. Use Result.Ok(value).");

            return Result<T>.Create(default!, failure.ValidationMessages);
        }

        public static Result Error(IEnumerable<ValidationMessage.ValidationMessage> validationMessages)
            => new Result(validationMessages);

        public static Result Error(ValidationMessage.ValidationMessage validationMessage)
            => new Result([validationMessage]);

        /// <summary>
        /// Creates a failed Result&lt;T&gt; with the specified validation key and no parameters.
        /// </summary>
        public static Result<T> Error<T>(ValidationKeyDefinition validationKey)
            => Create<T>(default!, new[] { ValidationMessage.ValidationMessage.Create(validationKey) });

        /// <summary>
        /// Creates a failed Result&lt;T&gt; with the specified validation key and a single parameter.
        /// </summary>
        // Priority 1 on both two-argument Error<T> overloads: with an explicit type argument, Error<string>(key, "x")
        // would otherwise bind to Error<TArgs>(key, TArgs) and return Result instead of Result<string>.
        [OverloadResolutionPriority(1)]
        [RequiresUnreferencedCode(TrimAnnotations.TypedResultObjectParameter)]
        public static Result<T> Error<T>(ValidationKeyDefinition validationKey, object? parameter)
            => Create<T>(default!, new[] { ValidationMessage.ValidationMessage.Create(validationKey, parameter) });

        /// <summary>
        /// Creates a failed Result&lt;T&gt; with the specified validation key and parameters.
        /// </summary>
        [OverloadResolutionPriority(1)]
        public static Result<T> Error<T>(ValidationKeyDefinition validationKey, object?[]? parameters)
            => Create<T>(default!, new[] { ValidationMessage.ValidationMessage.Create(validationKey, parameters) });

        public static implicit operator Result(ValidationMessage.ValidationMessage error) => Error(error);
    }
}
