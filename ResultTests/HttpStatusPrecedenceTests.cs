using System.Net;
using System.Reflection;
using JV.ResultUtilities;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

/// <summary>
/// Pins issue #42 in the core: <c>WithHttpStatusPriority</c> on a key, and the one rule
/// (<see cref="HttpStatusSelection"/>) that <c>result.GetHttpStatusCode()</c> applies: the highest declared
/// priority first, then the highest status. Only messages whose key declares a status take part.
/// </summary>
public class HttpStatusPrecedenceTests
{
    private static readonly ValidationKeyDefinition NotFound = ValidationKeyDefinition
        .Create("Order.NotFound").WithHttpStatusCode(HttpStatusCode.NotFound);

    private static readonly ValidationKeyDefinition Shipped = ValidationKeyDefinition
        .Create("Order.Shipped").WithHttpStatusCode(HttpStatusCode.Conflict);

    private static readonly ValidationKeyDefinition Plain = ValidationKeyDefinition.Create("Order.NameRequired");

    // Same discovery as KeyBuilderOrderIndependenceTests, so a parameter builder added later is covered.
    private static readonly MethodInfo[] ParameterBuilders = typeof(TranslationKeyBuilderExtensions)
        .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Where(m => !m.IsGenericMethodDefinition // WithEnumParameter<TEnum> takes a type argument; EnumLikeParameterTests covers it
                    && m.Name.StartsWith("With", StringComparison.Ordinal)
                    && m.Name.EndsWith("Parameter", StringComparison.Ordinal)
                    && m.ReturnType == typeof(ValidationKeyDefinition))
        .ToArray();

    private static readonly Dictionary<string, Func<ValidationKeyDefinition, ValidationKeyDefinition>> OtherBuilders =
        BuildOtherBuilders();

    public static TheoryData<string> Builders => new(OtherBuilders.Keys);

    private static Dictionary<string, Func<ValidationKeyDefinition, ValidationKeyDefinition>> BuildOtherBuilders()
    {
        var builders = ParameterBuilders.ToDictionary(
            m => m.Name,
            m => (Func<ValidationKeyDefinition, ValidationKeyDefinition>)(key =>
                (ValidationKeyDefinition)m.Invoke(null, [key, "value", null])!));
        builders["WithFieldName"] = key => key.WithFieldName("id");
        builders["WithMetadata"] = key => key.WithMetadata("severity", "warning");
        builders["WithHttpStatusCode"] = key => key.WithHttpStatusCode(HttpStatusCode.NotFound);
        return builders;
    }

    private static Result Failure(params ValidationKeyDefinition[] keys)
        => Result.Create(keys.Select(k => ValidationMessage.Create(k)).ToArray());

    [Fact]
    public void WithHttpStatusPriority_IsReadBack_AndAKeyWithoutOneReportsNone()
    {
        var key = NotFound.WithHttpStatusPriority(5);

        Assert.True(key.TryGetHttpStatusPriority(out var priority));
        Assert.Equal(5, priority);
        Assert.Equal(5, key.GetHttpStatusPriority());
        Assert.Equal(5, key.Metadata[ValidationKeyMetadata.HttpStatusPriority]);
        Assert.False(NotFound.TryGetHttpStatusPriority(out _));
        Assert.Null(NotFound.GetHttpStatusPriority());
    }

    [Fact]
    public void WithHttpStatusPriority_ReturnsACopy_AndReplacesAnEarlierPriority()
    {
        var first = NotFound.WithHttpStatusPriority(1);
        var second = first.WithHttpStatusPriority(2);

        Assert.Equal(1, first.GetHttpStatusPriority());
        Assert.Equal(2, second.GetHttpStatusPriority());
        Assert.Null(NotFound.GetHttpStatusPriority());
    }

    [Theory]
    [MemberData(nameof(Builders))]
    public void WithHttpStatusPriority_SurvivesEveryOtherBuilder_InEitherOrder(string builder)
    {
        var start = ValidationKeyDefinition.Create("Order.NotFound");

        var priorityFirst = OtherBuilders[builder](start.WithHttpStatusPriority(3));
        var priorityLast = OtherBuilders[builder](start).WithHttpStatusPriority(3);

        Assert.Equal(3, priorityFirst.GetHttpStatusPriority());
        Assert.Equal(3, priorityLast.GetHttpStatusPriority());
        Assert.Equal(priorityLast.Metadata.OrderBy(e => e.Key), priorityFirst.Metadata.OrderBy(e => e.Key));
    }

    [Fact]
    public void WithHttpStatusPriority_RejectsANullKey()
        => Assert.Throws<ArgumentNullException>(() => ((ValidationKeyDefinition)null!).WithHttpStatusPriority(1));

    [Fact]
    public void Status_404And409_WithoutPriorities_TheHighestWins()
        => Assert.Equal(HttpStatusCode.Conflict, Failure(NotFound, Shipped).GetHttpStatusCode());

    [Fact]
    public void Status_404And409_TheKeyWithTheHigherPriorityWins_InEitherOrder()
    {
        var notFoundFirst = NotFound.WithHttpStatusPriority(1);

        Assert.Equal(HttpStatusCode.NotFound, Failure(notFoundFirst, Shipped).GetHttpStatusCode());
        Assert.Equal(HttpStatusCode.NotFound, Failure(Shipped, notFoundFirst).GetHttpStatusCode());
        Assert.Equal(HttpStatusCode.Conflict, Failure(notFoundFirst, Shipped.WithHttpStatusPriority(2)).GetHttpStatusCode());
    }

    [Fact]
    public void Priority_OutranksAServerError()
    {
        var upstream = ValidationKeyDefinition.Create("Payment.Down").WithHttpStatusCode(HttpStatusCode.ServiceUnavailable);

        Assert.Equal(HttpStatusCode.NotFound, Failure(NotFound.WithHttpStatusPriority(1), upstream).GetHttpStatusCode());
    }

    [Fact]
    public void NegativePriority_YieldsToAKeyWithoutOne()
        => Assert.Equal(HttpStatusCode.NotFound, Failure(NotFound, Shipped.WithHttpStatusPriority(-1)).GetHttpStatusCode());

    [Fact]
    public void KeysWithoutAStatus_TakeNoPart_EvenWithAPriority()
    {
        Assert.Equal(HttpStatusCode.NotFound, Failure(NotFound, Plain).GetHttpStatusCode());
        Assert.Equal(HttpStatusCode.NotFound, Failure(NotFound, Plain.WithHttpStatusPriority(9)).GetHttpStatusCode());
        Assert.False(Failure(Plain.WithHttpStatusPriority(9)).TryGetHttpStatusCode(out _));
    }

    [Fact]
    public void Selection_AppliesThePrecedenceAboveThePriority_ThenTheStatus()
    {
        var candidates = new[]
        {
            (ValidationMessage.Create(NotFound), 404),
            (ValidationMessage.Create(Shipped.WithHttpStatusPriority(5)), 409),
            (ValidationMessage.Create(Plain), 400),
        };

        Assert.Equal(409, HttpStatusSelection.SelectStatus(candidates));
        Assert.Equal(400, HttpStatusSelection.SelectStatus(candidates, m => m.KeyDefinition == Plain ? 1 : 0));
    }

    [Fact]
    public void Selection_RejectsNoCandidates_AndAMissingMessage()
    {
        Assert.Throws<ArgumentException>(() => HttpStatusSelection.SelectStatus([]));
        Assert.Throws<ArgumentNullException>(() => HttpStatusSelection.SelectStatus(null!));
        Assert.Throws<ArgumentNullException>(() => HttpStatusSelection.SelectStatus([(ValidationMessage.Create(NotFound), 404)], null!));
        Assert.Throws<ArgumentException>(() => HttpStatusSelection.SelectStatus([(null!, 404)]));
    }
}
