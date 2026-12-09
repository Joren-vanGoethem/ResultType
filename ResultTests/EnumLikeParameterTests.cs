using JV.ResultUtilities;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

/// <summary>
/// <c>WithEnumParameter&lt;TEnum&gt;</c> accepts instances of one declared type, an enum or an enum-like class
/// whose <c>ToString()</c> names the value; the untyped <c>WithEnumParameter</c> keeps accepting any enum and
/// nothing else.
/// </summary>
public class EnumLikeParameterTests
{
    private enum Colour { Red }

    private enum Size { Large }

    /// <summary>A smart enum, as Ardalis.SmartEnum and similar libraries produce.</summary>
    private sealed class OrderState
    {
        public static readonly OrderState Shipped = new("Shipped");

        private OrderState(string name) => Name = name;

        public string Name { get; }

        public override string ToString() => Name;
    }

    private static readonly ValidationKeyDefinition StateKey =
        ValidationKeyDefinition.Create("order.state").WithEnumParameter<OrderState>("state");

    [Fact]
    public void TypedParameter_DeclaresTheEnumType()
    {
        var parameter = StateKey.Parameters.Single();

        Assert.Equal(ParameterType.Enum, parameter.Type);
        Assert.Equal(typeof(OrderState), parameter.EnumType);
        Assert.Null(ValidationKeyDefinition.Create("k").WithEnumParameter("state").Parameters[0].EnumType);
    }

    [Fact]
    public void TypedParameter_AcceptsASmartEnum_FormattedWithItsToString()
    {
        var message = ValidationMessage.Create(StateKey, OrderState.Shipped);

        Assert.Equal(["Shipped"], message.Parameters);
        Assert.Same(OrderState.Shipped, message.NamedParameters["state"]);
    }

    [Fact]
    public void TypedParameter_ReadsASmartEnumFromAnAnonymousObject()
    {
        var message = ValidationMessage.Create(StateKey, new { state = OrderState.Shipped });

        Assert.Equal(["Shipped"], message.Parameters);
    }

    [Fact]
    public void TypedParameter_UsesASmartEnumDefault()
    {
        var key = ValidationKeyDefinition.Create("order.state").WithEnumParameter<OrderState>("state", OrderState.Shipped);

        Assert.Equal(["Shipped"], ValidationMessage.Create(key, (object?[]?)null).Parameters);
    }

    [Fact]
    public void TypedParameter_RejectsAValueOfAnotherType()
    {
        Assert.False(StateKey.Parameters[0].ValidateValue("Shipped"));
        Assert.False(StateKey.Parameters[0].ValidateValue(Colour.Red));
        Assert.Throws<ArgumentException>(() => ValidationMessage.Create(StateKey, "Shipped"));
    }

    [Fact]
    public void TypedEnumParameter_RejectsAnotherEnum()
    {
        var key = ValidationKeyDefinition.Create("k").WithEnumParameter<Colour>("colour");

        Assert.True(key.Parameters[0].ValidateValue(Colour.Red));
        Assert.False(key.Parameters[0].ValidateValue(Size.Large));
    }

    [Fact]
    public void UntypedParameter_StillAcceptsAnyEnum_AndNothingElse()
    {
        var parameter = ValidationKeyDefinition.Create("k").WithEnumParameter("state").Parameters[0];

        Assert.True(parameter.ValidateValue(Colour.Red));
        Assert.True(parameter.ValidateValue(Size.Large));
        Assert.False(parameter.ValidateValue(OrderState.Shipped));
        Assert.False(parameter.ValidateValue("Red"));
        Assert.False(parameter.ValidateValue(new { state = Colour.Red }));
    }

    [Fact]
    public void TypedParameter_KeepsTheKeysFieldNameAndMetadata()
    {
        var key = ValidationKeyDefinition.Create("order.state").WithFieldName("state").WithMetadata("tier", "gold")
            .WithEnumParameter<OrderState>("state");

        Assert.Equal("state", key.FieldName);
        Assert.Equal("gold", key.Metadata["tier"]);
    }

    [Fact]
    public void TypedParameter_MarkedSensitive_KeepsItsEnumType_AndIsRedacted()
    {
        var single = StateKey.WithSensitiveParameter("state");
        var all = ValidationKeyDefinition.Create("order.state").WithSensitiveParameters().WithEnumParameter<OrderState>("state");

        foreach (var key in new[] { single, all })
        {
            Assert.True(key.Parameters[0].IsSensitive);
            Assert.Equal(typeof(OrderState), key.Parameters[0].EnumType);
            Assert.False(key.Parameters[0].ValidateValue(Colour.Red));

            var message = ValidationMessage.Create(key, OrderState.Shipped);
            Assert.Equal(["Shipped"], message.Parameters);
            Assert.Equal([ValidationParameter.RedactedValue], message.RedactedParameters);
        }
    }

    [Fact]
    public void EnumTypeConstructor_TakesIsSensitive()
    {
        var parameter = new ValidationParameter("state", typeof(OrderState), defaultValue: null, isSensitive: true);

        Assert.True(parameter.IsSensitive);
        Assert.Equal(ParameterType.Enum, parameter.Type);
        Assert.Equal(typeof(OrderState), parameter.EnumType);
        Assert.False(new ValidationParameter("state", typeof(OrderState)).IsSensitive);
    }

    [Fact]
    public void AFailedResult_WithATypedEnumParameter_SerializesWithoutTheEnumType()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(Result.Error(StateKey, OrderState.Shipped));

        Assert.Contains("\"Parameters\":[\"Shipped\"]", json);
        Assert.DoesNotContain("EnumType", json);
    }

    [Fact]
    public void EnumTypeConstructor_RejectsNull()
    {
        Assert.Throws<ArgumentNullException>(() => new ValidationParameter("state", (Type)null!));
    }
}
