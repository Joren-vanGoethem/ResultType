using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;
using JV.ResultUtilities;
using JV.ResultUtilities.Validation;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

/// <summary>
/// The generic parameter overloads exist so a trimmed or Native AOT app keeps an anonymous object's properties.
/// These tests pin which overload each common call shape binds to, that the generic and object-typed overloads
/// produce the same message, and that the trim annotations stay where they are.
/// </summary>
public class TrimSafeOverloadTests
{
    private static readonly ValidationKeyDefinition Limit = ValidationKeyDefinition.Create("trim.limit",
        new ValidationParameter("max", ParameterType.Integer),
        new ValidationParameter("field", ParameterType.String));

    private static readonly ValidationKeyDefinition Label = ValidationKeyDefinition.Create("trim.label",
        new ValidationParameter("label", ParameterType.String));

    private static readonly ValidationKeyDefinition Count = ValidationKeyDefinition.Create("trim.count",
        new ValidationParameter("n", ParameterType.Integer));

    #region Binding

    [Fact]
    public void Create_AnonymousObject_BindsToGenericOverload()
    {
        var method = BoundMethod(() => ValidationMessage.Create(Limit, new { max = 5, field = "x" }));

        Assert.True(method.IsGenericMethod);
        Assert.True(IsAnonymous(method.GetGenericArguments()[0]));
    }

    [Fact]
    public void Create_ScalarsAndDictionary_BindToGenericOverload()
    {
        Assert.Equal(typeof(int), GenericArgument(() => ValidationMessage.Create(Count, 5)));
        Assert.Equal(typeof(string), GenericArgument(() => ValidationMessage.Create(Label, "x")));
        Assert.Equal(typeof(Dictionary<string, object>),
            GenericArgument(() => ValidationMessage.Create(Limit, new Dictionary<string, object> { { "max", 5 }, { "field", "x" } })));
    }

    [Fact]
    public void Create_ObjectArrayNullAndObjectVariable_KeepTheirOverloads()
    {
        object boxed = new { max = 5, field = "x" };

        Assert.Equal([typeof(ValidationKeyDefinition), typeof(object[])],
            ParameterTypes(() => ValidationMessage.Create(Limit, new object[] { 5, "x" })));
        Assert.Equal([typeof(ValidationKeyDefinition), typeof(object[])],
            ParameterTypes(() => ValidationMessage.Create(Limit, null)));
        Assert.Equal([typeof(ValidationKeyDefinition), typeof(object)],
            ParameterTypes(() => ValidationMessage.Create(Limit, boxed)));
    }

    [Fact]
    public void ResultError_AnonymousObject_BindsToGenericOverload()
    {
        var method = BoundMethod(() => Result.Error(Limit, new { max = 5, field = "x" }));

        Assert.True(method.IsGenericMethod);
        Assert.Equal(typeof(Result), method.ReturnType);
    }

    [Fact]
    public void ResultErrorOfT_ArgumentOfTheResultType_StillReturnsResultOfT()
    {
        // Without OverloadResolutionPriority these would bind to Error<TArgs>(key, TArgs) and return Result.
        var text = Result.Error<string>(Label, "x");
        var number = Result.Error<int>(Count, 5);

        Assert.IsType<Result<string>>(text);
        Assert.IsType<Result<int>>(number);
        Assert.Equal(typeof(Result<long>), BoundMethod(() => Result.Error<long>(Count, 5)).ReturnType);
    }

    [Fact]
    public void ResultError_AnonymousObject_ConvertsToResultOfT()
    {
        Result<int> result = Result.Error(Limit, new { max = 5, field = "x" });

        Assert.True(result.IsFailure);
        Assert.Equal(["5", "x"], result.ValidationMessages.Single().Parameters);
    }

    [Fact]
    public void KeyDefinitionMethods_AnonymousObject_BindToGenericOverloads()
    {
        Assert.True(BoundMethod(() => Limit.ValidateParameters(new { max = 5, field = "x" })).IsGenericMethod);
        Assert.True(BoundMethod(() => Limit.FormatParameters(new { max = 5, field = "x" })).IsGenericMethod);
        Assert.True(BoundMethod(() => Limit.ResolveParameterValues(new { max = 5, field = "x" })).IsGenericMethod);
    }

    #endregion

    #region Behaviour

    public static TheoryData<object> SameAsObjectOverloadInputs => new()
    {
        new { max = 5, field = "x" },
        new Dictionary<string, object> { ["max"] = 5, ["field"] = "x" },
        new object[] { 5, "x" },
        new List<object> { 5, "x" },
    };

    [Theory]
    [MemberData(nameof(SameAsObjectOverloadInputs))]
    public void GenericOverload_MatchesObjectOverload(object input)
    {
        var viaObject = ValidationMessage.Create(Limit, input);
        var viaGeneric = CreateGeneric(input);

        Assert.Equal(viaObject.Parameters, viaGeneric.Parameters);
        Assert.Equal(viaObject.RawParameters, viaGeneric.RawParameters);
        Assert.Equal(viaObject.NamedParameters, viaGeneric.NamedParameters);
    }

    [Fact]
    public void GenericOverload_SingleValue_FillsTheOneParameter()
    {
        var message = ValidationMessage.Create(Count, 42);

        Assert.Equal(["42"], message.Parameters);
        Assert.Equal(new object?[] { 42 }, message.RawParameters);
    }

    [Fact]
    public void GenericOverload_NullValue_ReportsZeroReceived()
    {
        var error = Assert.Throws<ArgumentException>(() => ValidationMessage.Create(Label, (string?)null));

        Assert.Contains("Received 0 parameters", error.Message);
        Assert.Equal("parameters", error.ParamName);
    }

    [Fact]
    public void BaseClassVariable_GenericOverloadReadsTheBaseType_AndSaysSo()
    {
        BaseArgs typedAsBase = new DerivedArgs { max = 5, field = "x" };

        var error = Assert.Throws<ArgumentException>(() => ValidationMessage.Create(Limit, typedAsBase));

        Assert.Equal(
            "Parameters do not match the required definition. Expected 2 parameters of types: max (Integer), field (String). " +
            "Received 1 parameters. The parameters were read through the public properties of their static type 'BaseArgs', " +
            "not of their runtime type 'DerivedArgs'. Pass a value typed as the concrete type, or call the object-typed " +
            "overload, for example ValidationMessage.Create(key, (object?)value). (Parameter 'parameters')",
            error.Message);
        Assert.Equal(["5", "x"], ValidationMessage.Create(Limit, (object)typedAsBase).Parameters);
    }

    [Fact]
    public void GenericPassThroughWithObject_ReadsNoProperties_AndSaysSo()
    {
        object boxed = new { max = 5, field = "x" };

        var error = Assert.Throws<ArgumentException>(() => Wrap(Limit, boxed));

        Assert.Contains("static type 'Object'", error.Message);
        Assert.Contains("ValidationMessage.Create(key, (object?)value)", error.Message);
        Assert.Equal(["5", "x"], WrapObject(Limit, boxed).Parameters);
    }

    [Fact]
    public void InheritedInterfaceVariable_ReadsOnlyItsOwnProperties_AndSaysSo()
    {
        ILimitArgs typedAsInterface = new LimitArgs(5, "x");

        var error = Assert.Throws<ArgumentException>(() => ValidationMessage.Create(Limit, typedAsInterface));

        Assert.Contains("static type 'ILimitArgs'", error.Message);
        Assert.Contains("runtime type 'LimitArgs'", error.Message);
        Assert.Equal(["5", "x"], ValidationMessage.Create(Limit, (object)typedAsInterface).Parameters);
        Assert.Equal(["5", "x"], ValidationMessage.Create(Limit, new LimitArgs(5, "x")).Parameters);
    }

    [Fact]
    public void ResolveParameterValues_StaticTypeMismatch_AddsTheHint()
    {
        BaseArgs typedAsBase = new DerivedArgs { max = 5, field = "x" };

        var error = Assert.Throws<ArgumentException>(() => Limit.ResolveParameterValues(typedAsBase));

        Assert.StartsWith("Parameters do not match the required definition. The parameters were read through", error.Message);
    }

    [Fact]
    public void Mismatch_WhenStaticTypeIsTheRuntimeType_HasNoHint()
    {
        int? boxedNullable = 5;

        var anonymous = Assert.Throws<ArgumentException>(() => ValidationMessage.Create(Limit, new { wrong = 1 }));
        var nullable = Assert.Throws<ArgumentException>(() => ValidationMessage.Create(Limit, boxedNullable));
        var resolve = Assert.Throws<ArgumentException>(() => Limit.ResolveParameterValues(new { wrong = 1 }));

        Assert.DoesNotContain("static type", anonymous.Message);
        Assert.DoesNotContain("static type", nullable.Message);
        Assert.Equal("Parameters do not match the required definition (Parameter 'parameters')", resolve.Message);
    }

    [Fact]
    public void KeyDefinitionGenericMethods_MatchObjectMethods()
    {
        var args = new { max = 5, field = "x" };

        Assert.True(Limit.ValidateParameters(args));
        Assert.Equal(["5", "x"], Limit.FormatParameters(args));
        Assert.Equal([5, "x"], Limit.ResolveParameterValues(args));
        Assert.False(Limit.ValidateParameters(new { max = 5 }));
        Assert.Throws<ArgumentException>(() => Limit.ResolveParameterValues(new { max = 5 }));
    }

    #endregion

    #region Result<TValue>.Error

    private sealed record User(string Name);

    [Fact]
    public void TypedError_SingleValueAndAnonymous_BindToGenericOverload()
    {
        Assert.Equal(typeof(Guid), GenericArgument(() => Result<User>.Error(Label, Guid.Empty)));
        Assert.Equal(typeof(string), GenericArgument(() => Result<User>.Error(Label, "x")));
        Assert.True(IsAnonymous(GenericArgument(() => Result<User>.Error(Limit, new { max = 5, field = "x" }))));
    }

    [Fact]
    public void TypedError_ArrayNullAndNoParameters_BindToNonGenericOverloads()
    {
        Assert.Equal([typeof(ValidationKeyDefinition), typeof(object[])],
            ParameterTypes(() => Result<User>.Error(Limit, new object[] { 5, "x" })));
        Assert.Equal([typeof(ValidationKeyDefinition), typeof(object[])],
            ParameterTypes(() => Result<User>.Error(Limit, 5, "x")));
        Assert.Equal([typeof(ValidationKeyDefinition), typeof(object[])],
            ParameterTypes(() => Result<User>.Error(Limit, null)));
        Assert.Equal([typeof(ValidationKeyDefinition)], ParameterTypes(() => Result<User>.Error(Limit)));
    }

    [Fact]
    public void TypedError_MatchesResultErrorOfT()
    {
        var viaTypedClass = Result<User>.Error(Limit, new { max = 5, field = "x" });
        var viaGenericMethod = Result.Error<User>(Limit, new { max = 5, field = "x" });

        Assert.IsType<Result<User>>(viaTypedClass);
        Assert.True(viaTypedClass.IsFailure);
        Assert.Equal(viaGenericMethod.ValidationMessages.Single().Parameters, viaTypedClass.ValidationMessages.Single().Parameters);
        Assert.Equal(["7"], Result<User>.Error(Count, 7).ValidationMessages.Single().Parameters);
        Assert.Empty(Result<User>.Error(ValidationKeyDefinition.Create("trim.none")).ValidationMessages.Single().Parameters);
    }

    #endregion

    #region Subclass constructors

    private static readonly ValidationKeyDefinition Defaulted = ValidationKeyDefinition.Create("trim.defaulted",
        new ValidationParameter("n", ParameterType.Integer, 3));

    private sealed class CustomMessage : ValidationMessage
    {
        public CustomMessage(ValidationKeyDefinition key) : base(key, null) { }

        public CustomMessage(ValidationKeyDefinition key, object?[] parameters) : base(key, parameters) { }
    }

    [Fact]
    public void SubclassBaseCallWithNull_BindsThePositionalConstructor_AndUsesDefaults()
    {
        var message = new CustomMessage(Defaulted);

        Assert.Equal(["3"], message.Parameters);
        Assert.Null(message.RawParameters);
    }

    [Fact]
    public void SubclassBaseCallWithArray_ResolvesPositionally()
    {
        var message = new CustomMessage(Limit, [5, "x"]);

        Assert.Equal(["5", "x"], message.Parameters);
    }

    #endregion

    #region RuleBuilder.WithMessage

    private sealed record Model(string Name);

    private sealed class LimitValidator : AbstractValidator<Model>
    {
        public RuleBuilder<Model, string> Name() => RuleFor(m => m.Name).Must(_ => false);
    }

    [Fact]
    public void WithMessage_AnonymousFactory_BindsToGenericOverloadAndResolves()
    {
        var validator = new LimitValidator();

        var method = BoundMethod(() => validator.Name().WithMessage(Limit, m => new { max = 5, field = m.Name }));
        validator.Name().WithMessage(Limit, m => new { max = 5, field = m.Name });
        var message = validator.Validate(new Model("bob")).ValidationMessages.Single();

        Assert.True(method.IsGenericMethod);
        Assert.Equal(["5", "bob"], message.Parameters);
        Assert.Equal("Name", message.KeyDefinition.FieldName);
    }

    [Fact]
    public void WithMessage_ObjectFactory_StillResolvesTheRuntimeType()
    {
        var validator = new LimitValidator();
        Func<Model, object> factory = m => new { max = 5, field = m.Name };

        validator.Name().WithMessage(Limit, factory);
        var message = validator.Validate(new Model("bob")).ValidationMessages.Single();

        Assert.Equal(["5", "bob"], message.Parameters);
    }

    [Fact]
    public void WithMessage_GenericNullFactory_Throws()
    {
        var validator = new LimitValidator();

        Assert.Throws<ArgumentNullException>(() => validator.Name().WithMessage<string>(Label, null!));
    }

    #endregion

    #region Annotations

    public static TheoryData<string> ObjectTypedEntryPoints => new()
    {
        "ValidationMessage.Create(ValidationKeyDefinition, Object)",
        "ValidationMessage..ctor(ValidationKeyDefinition, Object)",
        "Result.Error(ValidationKeyDefinition, Object)",
        "Result.Error<1>(ValidationKeyDefinition, Object)",
        "ValidationKeyDefinition.ValidateParameters(Object)",
        "ValidationKeyDefinition.FormatParameters(Object)",
        "ValidationKeyDefinition.ResolveParameterValues(Object)",
        "RuleBuilder`2.WithMessage(ValidationKeyDefinition, Func`2)",
    };

    [Theory]
    [MemberData(nameof(ObjectTypedEntryPoints))]
    public void ObjectTypedEntryPoints_RequireUnreferencedCode(string signature)
    {
        var method = PublicMethods().Single(m => Signature(m) == signature);

        Assert.NotNull(method.GetCustomAttribute<RequiresUnreferencedCodeAttribute>());
    }

    [Fact]
    public void GenericEntryPoints_KeepPublicProperties_AndRequireNothing()
    {
        var generic = PublicMethods()
            .OfType<MethodInfo>()
            .Where(m => m.IsGenericMethodDefinition && m.GetGenericArguments()[0].Name == "TArgs")
            .ToList();

        Assert.Equal(7, generic.Count);
        Assert.All(generic, m =>
        {
            Assert.Null(m.GetCustomAttribute<RequiresUnreferencedCodeAttribute>());
            var keep = m.GetGenericArguments()[0].GetCustomAttribute<DynamicallyAccessedMembersAttribute>();
            Assert.Equal(DynamicallyAccessedMemberTypes.PublicProperties, keep?.MemberTypes);
        });
    }

    [Fact]
    public void PositionalEntryPoints_RequireNothing()
    {
        var positional = PublicMethods()
            .Where(m => m.GetParameters().Any(p => p.ParameterType == typeof(object[])))
            .ToList();

        Assert.NotEmpty(positional);
        Assert.All(positional, m => Assert.Null(m.GetCustomAttribute<RequiresUnreferencedCodeAttribute>()));
    }

    #endregion

    private static ValidationMessage CreateGeneric(object input) => input switch
    {
        object[] array => ValidationMessage.Create<object[]>(Limit, array),
        Dictionary<string, object> dictionary => ValidationMessage.Create(Limit, dictionary),
        List<object> list => ValidationMessage.Create(Limit, list),
        _ => ValidationMessage.Create(Limit, new { max = 5, field = "x" }),
    };

    private static ValidationMessage Wrap<T>(ValidationKeyDefinition key, T x) => ValidationMessage.Create(key, x);

    private static ValidationMessage WrapObject(ValidationKeyDefinition key, object? x) => ValidationMessage.Create(key, (object?)x);

    private static MethodInfo BoundMethod(Expression<Func<object>> call) => FindCall(call.Body).Method;

    private static Type GenericArgument(Expression<Func<object>> call) => BoundMethod(call).GetGenericArguments().Single();

    private static Type[] ParameterTypes(Expression<Func<object>> call) =>
        BoundMethod(call).GetParameters().Select(p => p.ParameterType).ToArray();

    private static MethodCallExpression FindCall(Expression body) => body switch
    {
        UnaryExpression unary => FindCall(unary.Operand),
        MethodCallExpression call => call,
        _ => throw new InvalidOperationException($"No method call in {body}"),
    };

    private static bool IsAnonymous(Type type) => type.Name.Contains("AnonymousType");

    private static IEnumerable<MethodBase> PublicMethods()
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                   BindingFlags.Static | BindingFlags.DeclaredOnly;
        Type[] types = [typeof(ValidationMessage), typeof(Result), typeof(Result<>), typeof(ValidationKeyDefinition), typeof(RuleBuilder<,>)];
        return types.SelectMany(t => t.GetMethods(flags).Cast<MethodBase>().Concat(t.GetConstructors(flags)))
            .Where(m => m.IsPublic || m.IsFamily);
    }

    private static string Signature(MethodBase method)
    {
        var parameters = string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name));
        var arity = method.IsGenericMethod ? $"<{method.GetGenericArguments().Length}>" : "";
        return $"{method.DeclaringType!.Name}.{method.Name}{arity}({parameters})";
    }

    public interface IMaxArgs
    {
        int max { get; }
    }

    public interface ILimitArgs : IMaxArgs
    {
        string field { get; }
    }

    public sealed record LimitArgs(int max, string field) : ILimitArgs;

    public class BaseArgs
    {
        public int max { get; set; }
    }

    public class DerivedArgs : BaseArgs
    {
        public string field { get; set; } = "";
    }
}
