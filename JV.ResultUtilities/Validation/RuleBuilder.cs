using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using JV.ResultUtilities.ValidationMessage;
using JV.ResultUtilities.ValidationPipeline;

namespace JV.ResultUtilities.Validation;

public class RuleBuilder<T, TProperty>
{
    private readonly ValidationPipeline<T> _pipeline;
    private readonly Func<T, TProperty> _accessor;
    private RuleConfig? _lastRuleConfig;

    internal string PropertyName { get; }

    internal RuleBuilder(ValidationPipeline<T> pipeline, Func<T, TProperty> accessor, string propertyName)
    {
        _pipeline = pipeline;
        _accessor = accessor;
        PropertyName = propertyName;
    }

    /// <summary>
    /// Adds a synchronous validation rule to the pipeline.
    /// </summary>
    internal RuleBuilder<T, TProperty> AddSyncRule(
        Func<TProperty, bool> predicate,
        ValidationKeyDefinition defaultKey,
        Func<T, object?[]> defaultParameters)
    {
        var config = StartRule(defaultKey, defaultParameters);
        _pipeline.AddRule(instance =>
        {
            if (predicate(_accessor(instance)))
                return Result.Ok();

            return config.ToFailure(instance);
        });

        return this;
    }

    /// <summary>
    /// Adds an asynchronous validation rule to the pipeline. The predicate receives the token
    /// passed to <c>ValidateAsync</c>.
    /// </summary>
    internal RuleBuilder<T, TProperty> AddAsyncRule(
        Func<TProperty, CancellationToken, Task<bool>> predicate,
        ValidationKeyDefinition defaultKey,
        Func<T, object?[]> defaultParameters)
    {
        var config = StartRule(defaultKey, defaultParameters);
        _pipeline.AddRule(async (instance, cancellationToken) =>
        {
            if (await predicate(_accessor(instance), cancellationToken))
                return Result.Ok();

            return config.ToFailure(instance);
        });

        return this;
    }

    private RuleConfig StartRule(ValidationKeyDefinition defaultKey, Func<T, object?[]> defaultParameters)
    {
        _lastRuleConfig = new RuleConfig(
            defaultKey.WithFieldName(PropertyName),
            instance => ParameterSnapshot.Of(defaultParameters(instance)));
        return _lastRuleConfig;
    }

    /// <summary>
    /// Validates using a custom synchronous predicate. Uses default "Validation.Predicate" key.
    /// </summary>
    public RuleBuilder<T, TProperty> Must(Func<TProperty, bool> predicate)
    {
        return AddSyncRule(predicate, BuiltInValidationKeys.Predicate, _ => [PropertyName]);
    }

    /// <summary>
    /// Validates using a custom asynchronous predicate. Uses default "Validation.Predicate" key.
    /// </summary>
    public RuleBuilder<T, TProperty> MustAsync(Func<TProperty, Task<bool>> predicate)
    {
        return MustAsync((value, _) => predicate(value));
    }

    /// <summary>
    /// Validates using a custom asynchronous predicate that receives the token passed to
    /// <c>ValidateAsync</c>, so a database or HTTP lookup can stop when the caller cancels.
    /// Uses default "Validation.Predicate" key.
    /// </summary>
    public RuleBuilder<T, TProperty> MustAsync(Func<TProperty, CancellationToken, Task<bool>> predicate)
    {
        return AddAsyncRule(predicate, BuiltInValidationKeys.Predicate, _ => [PropertyName]);
    }

    /// <summary>
    /// Overrides the ValidationKeyDefinition for the most recently added rule.
    /// Use this for parameterless custom keys.
    /// </summary>
    public RuleBuilder<T, TProperty> WithMessage(ValidationKeyDefinition key)
    {
        return OverrideLastRule(key, null);
    }

    /// <summary>
    /// Overrides the ValidationKeyDefinition and parameters for the most recently added rule.
    /// The parametersFactory receives the validated instance and should return an object
    /// matching the custom key's parameter definition (anonymous object, object[], or single value).
    /// A lambda that returns an anonymous object binds to <see cref="WithMessage{TArgs}"/> instead; this
    /// overload is what a factory typed to return <see cref="object"/> binds to.
    /// </summary>
    [RequiresUnreferencedCode(TrimMessages.ObjectParameters)]
    public RuleBuilder<T, TProperty> WithMessage(ValidationKeyDefinition key, Func<T, object> parametersFactory)
    {
        Func<T, ParameterSnapshot>? snapshots = parametersFactory is null
            ? null
            : instance => ParameterSnapshot.OfRuntimeType(parametersFactory(instance));
        return OverrideLastRule(key, snapshots);
    }

    /// <summary>
    /// Overrides the ValidationKeyDefinition and parameters for the most recently added rule, with a factory
    /// whose return type is known: <c>WithMessage(key, x => new { max = x.Limit })</c>. The properties are read
    /// from <typeparamref name="TArgs"/>, which the trimmer keeps, so the rule is safe in a trimmed or Native AOT app.
    /// </summary>
    public RuleBuilder<T, TProperty> WithMessage<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TArgs>(
        ValidationKeyDefinition key, Func<T, TArgs> parametersFactory)
    {
        ArgumentNullException.ThrowIfNull(parametersFactory);
        return OverrideLastRule(key, instance => ParameterSnapshot.Of(parametersFactory(instance)));
    }

    private RuleBuilder<T, TProperty> OverrideLastRule(ValidationKeyDefinition key, Func<T, ParameterSnapshot>? snapshots)
    {
        if (_lastRuleConfig is null)
            throw new InvalidOperationException("WithMessage must be called after a rule method.");

        _lastRuleConfig.Key = key.WithFieldName(PropertyName);
        _lastRuleConfig.ParametersFactory = snapshots;
        return this;
    }

    private sealed class RuleConfig(ValidationKeyDefinition key, Func<T, ParameterSnapshot>? parametersFactory)
    {
        public ValidationKeyDefinition Key { get; set; } = key;
        public Func<T, ParameterSnapshot>? ParametersFactory { get; set; } = parametersFactory;

        public Result ToFailure(T instance)
        {
            var snapshot = ParametersFactory?.Invoke(instance);
            if (snapshot is not { Value: not null } parameters)
                return Result.Error(Key);

            return Result.Error(ValidationMessage.ValidationMessage.FromSnapshot(Key, parameters));
        }
    }
}
