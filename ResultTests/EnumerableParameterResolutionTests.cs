using System.Collections;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

/// <summary>
/// Validation and resolution must read the same input the same way: whenever <c>ValidateParameters</c> accepts a
/// value, <c>Create</c> succeeds with it and <c>ResolveParameterValues</c> fills the slots validation checked.
/// These tests pin that for enumerables whose item count does not match the key, which once validated through
/// their properties but resolved the whole enumerable into the single slot.
/// </summary>
public class EnumerableParameterResolutionTests
{
    private static readonly ValidationKeyDefinition IntCount =
        ValidationKeyDefinition.Create("K.TooMany").WithIntParameter("Count");

    private static readonly ValidationKeyDefinition LengthWithUnit =
        ValidationKeyDefinition.Create("K.TooLong").WithIntParameter("Length").WithStringParameter("unit", "items");

    private static readonly ValidationKeyDefinition BasketTotal =
        ValidationKeyDefinition.Create("Basket.TotalTooHigh").WithDecimalParameter("Total");

    private static readonly ValidationKeyDefinition IntValue =
        ValidationKeyDefinition.Create("K.Value").WithIntParameter("value");

    private static readonly ValidationKeyDefinition StringName =
        ValidationKeyDefinition.Create("K.Name").WithStringParameter("name");

    private static readonly ValidationKeyDefinition ValueWithUnit =
        ValidationKeyDefinition.Create("K.ValueUnit").WithIntParameter("value").WithStringParameter("unit", "items");

    private static readonly ValidationKeyDefinition DefaultedFirstThenInt =
        ValidationKeyDefinition.Create("K.UnitCount").WithStringParameter("unit", "items").WithIntParameter("count");

    private static readonly ValidationKeyDefinition DefaultedFirstThenString =
        ValidationKeyDefinition.Create("K.CountName").WithIntParameter("count", 1).WithStringParameter("name");

    private static readonly ValidationKeyDefinition NameAndAge =
        ValidationKeyDefinition.Create("K.NameAge").WithStringParameter("name").WithIntParameter("age");

    private sealed class Basket(List<string> lines, decimal total) : IEnumerable<string>
    {
        public decimal Total { get; } = total;
        public IEnumerator<string> GetEnumerator() => lines.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class BasketWithTextTotal(List<string> lines) : IEnumerable<string>
    {
        public string Total { get; } = "not a number";
        public IEnumerator<string> GetEnumerator() => lines.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    #region The inputs from the issue that ValidateParameters accepted and Create threw on

    [Fact]
    public void Create_ListWhoseCountPropertyNamesTheParameter_UsesTheProperty()
    {
        object value = new List<int> { 1, 2, 3 };

        Assert.True(IntCount.ValidateParameters(value));
        Assert.Equal(["3"], ValidationMessage.Create(IntCount, value).Parameters);
        Assert.Equal([3], IntCount.ResolveParameterValues(value));
    }

    [Fact]
    public void Create_ArrayWhoseLengthPropertyNamesTheRequiredParameter_UsesThePropertyAndTheDefault()
    {
        object value = new[] { 1, 2, 3 };

        Assert.True(LengthWithUnit.ValidateParameters(value));
        Assert.Equal(["3", "items"], ValidationMessage.Create(LengthWithUnit, value).Parameters);
        Assert.Equal([3, "items"], LengthWithUnit.ResolveParameterValues(value));
    }

    [Fact]
    public void Create_EnumerableDomainTypeWithANamedProperty_UsesTheProperty()
    {
        object value = new Basket(["apple", "pear"], 12.50m);

        Assert.True(BasketTotal.ValidateParameters(value));
        Assert.Equal(["12.50"], ValidationMessage.Create(BasketTotal, value).Parameters);
        Assert.Equal([12.50m], BasketTotal.ResolveParameterValues(value));
        Assert.Equal(["12.50"], BasketTotal.FormatParameters(value));
    }

    [Fact]
    public void GenericOverloads_TriggeringInputs_ReadTheStaticTypesProperties()
    {
        var list = new List<int> { 1, 2, 3 };
        var array = new[] { 1, 2, 3 };
        var basket = new Basket(["apple", "pear"], 12.50m);

        Assert.True(IntCount.ValidateParameters(list));
        Assert.Equal(["3"], ValidationMessage.Create(IntCount, list).Parameters);
        Assert.True(LengthWithUnit.ValidateParameters(array));
        Assert.Equal(["3", "items"], ValidationMessage.Create(LengthWithUnit, array).Parameters);
        Assert.True(BasketTotal.ValidateParameters(basket));
        Assert.Equal(["12.50"], ValidationMessage.Create(BasketTotal, basket).Parameters);
        Assert.Equal([12.50m], BasketTotal.ResolveParameterValues(basket));
    }

    #endregion

    #region Inputs that both sides reject

    [Fact]
    public void Create_ListWithoutAMatchingProperty_IsRejectedByBoth()
    {
        AssertRejectedByBoth(IntValue, new List<int> { 1, 2, 3 });
    }

    [Fact]
    public void Create_StringListWithoutAMatchingProperty_IsRejectedByBoth()
    {
        AssertRejectedByBoth(StringName, new List<string> { "a", "b" });
    }

    [Fact]
    public void Create_ArrayWithoutAMatchingPropertyForTheRequiredParameter_IsRejectedByBoth()
    {
        AssertRejectedByBoth(ValueWithUnit, new[] { 1, 2, 3 });
    }

    [Fact]
    public void Create_EnumerableWhosePropertyHasTheWrongType_IsRejectedByBoth()
    {
        AssertRejectedByBoth(BasketTotal, new BasketWithTextTotal(["apple", "pear"]));
    }

    private static void AssertRejectedByBoth(ValidationKeyDefinition key, object value)
    {
        Assert.False(key.ValidateParameters(value));
        var error = Assert.Throws<ArgumentException>(() => ValidationMessage.Create(key, value));
        Assert.StartsWith("Parameters do not match the required definition", error.Message);
        Assert.Throws<ArgumentException>(() => key.ResolveParameterValues(value));
    }

    #endregion

    #region A single string fills the slot that has no default

    [Fact]
    public void Create_SingleStringWhenTheFirstParameterHasADefault_IsCheckedAgainstTheSlotItFills()
    {
        // The string fills `count` (Integer), the one parameter without a default, so it must be checked
        // against `count`, not against the defaulted `unit` before it.
        AssertRejectedByBoth(DefaultedFirstThenInt, "abc");
    }

    [Fact]
    public void Create_SingleStringForTheOneRequiredStringParameter_IsAccepted()
    {
        Assert.True(DefaultedFirstThenString.ValidateParameters("abc"));
        Assert.Equal(["1", "abc"], ValidationMessage.Create(DefaultedFirstThenString, "abc").Parameters);
        Assert.Equal([1, "abc"], DefaultedFirstThenString.ResolveParameterValues("abc"));
    }

    #endregion

    #region ValidateParameters agrees with Create and ResolveParameterValues

    public static TheoryData<string, ValidationKeyDefinition, object?> KeysAndInputs()
    {
        var keys = new (string Name, ValidationKeyDefinition Key)[]
        {
            (nameof(IntCount), IntCount),
            (nameof(LengthWithUnit), LengthWithUnit),
            (nameof(BasketTotal), BasketTotal),
            (nameof(IntValue), IntValue),
            (nameof(StringName), StringName),
            (nameof(ValueWithUnit), ValueWithUnit),
            (nameof(DefaultedFirstThenInt), DefaultedFirstThenInt),
            (nameof(DefaultedFirstThenString), DefaultedFirstThenString),
            (nameof(NameAndAge), NameAndAge),
        };

        var inputs = new object?[]
        {
            null,
            5,
            12.50m,
            "abc",
            "42",
            new object[] { 5 },
            new object[] { "John", 30 },
            new List<int> { 7 },
            new List<int> { 1, 2, 3 },
            new List<string> { "x" },
            new List<string> { "a", "b" },
            new List<object> { "John", 30 },
            new[] { 1, 2, 3 },
            new Basket(["apple", "pear"], 12.50m),
            new Basket(["apple"], 4m),
            new BasketWithTextTotal(["apple", "pear"]),
            new Dictionary<string, object> { { "Count", 4 }, { "name", "n" } },
            new { Count = 2, Total = 1.5m, value = 9, name = "John", age = 30, count = 3 },
            new { Length = "not a number" },
        };

        var data = new TheoryData<string, ValidationKeyDefinition, object?>();
        foreach (var (name, key) in keys)
        {
            foreach (var input in inputs)
                data.Add(name, key, input);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(KeysAndInputs))]
    public void ValidateParameters_True_ImpliesCreateAndResolveAgree(string keyName, ValidationKeyDefinition key, object? input)
    {
        _ = keyName; // Shown in the test name so a failing case says which key it ran against.

        if (!key.ValidateParameters(input))
        {
            Assert.Throws<ArgumentException>(() => ValidationMessage.Create(key, input));
            Assert.Throws<ArgumentException>(() => key.ResolveParameterValues(input));
            return;
        }

        var message = ValidationMessage.Create(key, input);
        var resolved = key.ResolveParameterValues(input);

        Assert.Equal(key.Parameters.Count, resolved.Length);
        Assert.Equal(resolved, message.NamedParameters.Values);
        Assert.Equal(message.Parameters, key.FormatParameters(input));
    }

    #endregion
}
