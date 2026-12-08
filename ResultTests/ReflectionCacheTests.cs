using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

/// <summary>
/// Creating a message from an anonymous object used to reflect over its type on every call and to run
/// ValidateParameters twice. These tests pin the behaviour that must not move while that cost goes away:
/// every input shape resolves to the same Parameters, NamedParameters and RawParameters, and every
/// rejected input fails with the same exception and message.
/// </summary>
public class ReflectionCacheBehaviourTests
{
    private static readonly ValidationKeyDefinition Range = ValidationKeyDefinition.Create("probe.range",
        new ValidationParameter("min", ParameterType.Integer),
        new ValidationParameter("max", ParameterType.Integer, 10),
        new ValidationParameter("label", ParameterType.String, "n/a"));

    private const string RangeMismatch =
        "Parameters do not match the required definition. Expected 3 parameters of types: " +
        "min (Integer), max (Integer), label (String). Received {0} parameters. (Parameter 'parameters')";

    public static TheoryData<string, object, string[]> AcceptedInputs => new()
    {
        { "anonymous, all named", new { min = 1, max = 5, label = "x" }, ["1", "5", "x"] },
        { "anonymous, other order, default filled", new { label = "x", min = 1 }, ["1", "10", "x"] },
        { "anonymous, surplus property ignored", new { min = 1, extra = true }, ["1", "10", "n/a"] },
        { "dictionary", new Dictionary<string, object> { ["min"] = 1, ["max"] = 5 }, ["1", "5", "n/a"] },
        { "object[]", new object[] { 1, 5, "x" }, ["1", "5", "x"] },
        { "single int", 3, ["3", "10", "n/a"] },
        { "single decimal", 3m, ["3", "10", "n/a"] },
        { "single string", "7", ["7", "10", "n/a"] },
        { "list, positional", new List<object> { 1, 5, "x" }, ["1", "5", "x"] },
    };

    [Theory]
    [MemberData(nameof(AcceptedInputs))]
    public void Create_ResolvesEveryInputShape(string shape, object input, string[] expected)
    {
        var message = ValidationMessage.Create(Range, input);

        Assert.True(expected.SequenceEqual(message.Parameters), shape);
        Assert.Equal(expected, Range.FormatParameters(input));
        Assert.Equal(["min", "max", "label"], message.NamedParameters.Keys);
        Assert.Equal(Range.ResolveParameterValues(input), message.NamedParameters.Values);
    }

    [Fact]
    public void Create_KeepsRawParameters()
    {
        var positional = new object[] { 1, 5, "x" };
        var anonymous = new { min = 1 };

        Assert.Same(positional, ValidationMessage.Create(Range, positional).RawParameters);
        Assert.Equal([anonymous], ValidationMessage.Create(Range, anonymous).RawParameters);
        Assert.Null(ValidationMessage.Create(ValidationKeyDefinition.Create("probe.none"), (object?)null).RawParameters);
    }

    [Fact]
    public void Create_AnonymousObject_KeepsRawValuesBeforeFormatting()
    {
        var message = ValidationMessage.Create(Range, new { min = 1L, label = "x" });

        Assert.Equal(1L, message.NamedParameters["min"]);
        Assert.Equal(10, message.NamedParameters["max"]);
        Assert.Equal("x", message.NamedParameters["label"]);
    }

    public static TheoryData<string, object, int> RejectedInputs => new()
    {
        { "anonymous, required missing", new { max = 5 }, 1 },
        { "anonymous, wrong type", new { min = "abc", max = 5 }, 2 },
        { "object[], wrong count", new object[] { 1, 5 }, 2 },
        { "dictionary, required missing", new Dictionary<string, object> { ["max"] = 5 }, 1 },
        // The count covers every public property, including the indexer and the write-only one.
        { "indexer and write-only property", new IndexedValue(), 3 },
    };

    [Theory]
    [MemberData(nameof(RejectedInputs))]
    public void Create_RejectsWithTheSameMessage(string shape, object input, int receivedCount)
    {
        var error = Assert.Throws<ArgumentException>(() => ValidationMessage.Create(Range, input));

        Assert.Equal(string.Format(RangeMismatch, receivedCount), error.Message);
        Assert.True(error.ParamName == "parameters", shape);
    }

    [Fact]
    public void ResolveParameterValues_StillValidatesWhenCalledDirectly()
    {
        var error = Assert.Throws<ArgumentException>(() => Range.ResolveParameterValues(new { max = 5 }));

        Assert.Equal("Parameters do not match the required definition (Parameter 'parameters')", error.Message);
    }

    private sealed class IndexedValue
    {
        public string this[int index] => InvariantTextFor(index);

        public int Other { get; } = 1;

        public int WriteOnly
        {
            set => _ = value;
        }

        private static string InvariantTextFor(int index) => index.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// ValidateParameters must run once per message. A value whose ToString counts its calls makes every
/// ValidateValue on it visible: constructing a message may cost one ValidateParameters plus one
/// FormatValue, and no more. Before the fix the constructor validated twice.
/// </summary>
public class ValidateOncePerMessageTests
{
    private static readonly ValidationKeyDefinition Limit = ValidationKeyDefinition.Create("probe.limit",
        new ValidationParameter("max", ParameterType.Integer),
        new ValidationParameter("field", ParameterType.String));

    public sealed class CountingNumber
    {
        private int _calls;

        public int Calls => _calls;

        public override string ToString()
        {
            Interlocked.Increment(ref _calls);
            return "5";
        }
    }

    private static int CallsDuring(CountingNumber value, Action action)
    {
        var before = value.Calls;
        action();
        return value.Calls - before;
    }

    public static TheoryData<string, Func<CountingNumber, object>> Shapes => new()
    {
        { "anonymous", value => new { max = value, field = "name" } },
        { "dictionary", value => new Dictionary<string, object> { ["max"] = value, ["field"] = "name" } },
        { "object[]", value => new object[] { value, "name" } },
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void Create_ValidatesOnce(string shape, Func<CountingNumber, object> build)
    {
        var value = new CountingNumber();
        var input = build(value);

        var oneValidation = CallsDuring(value, () => Limit.ValidateParameters(input));
        var oneFormat = CallsDuring(value, () => Limit.Parameters[0].FormatValue(value));
        var construction = CallsDuring(value, () => ValidationMessage.Create(Limit, input));

        Assert.True(oneValidation > 0, shape);
        Assert.Equal(oneValidation + oneFormat, construction);
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void ResolveParameterValues_ValidatesOnceWhenCalledDirectly(string shape, Func<CountingNumber, object> build)
    {
        var value = new CountingNumber();
        var input = build(value);

        var oneValidation = CallsDuring(value, () => Limit.ValidateParameters(input));
        var resolve = CallsDuring(value, () => Limit.ResolveParameterValues(input));

        Assert.True(oneValidation > 0, shape);
        Assert.Equal(oneValidation, resolve);
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TypePropertyCacheCollection
{
    // TypePropertyCache.ReflectionCount is process-wide; nothing else may create messages while it is read.
    public const string Name = "TypePropertyCache";
}

/// <summary>
/// The properties of a parameter object's type are read once per type, then served from
/// TypePropertyCache. Every anonymous type below is used by this class only, so the first message
/// built from it is the cache's first sight of it.
/// </summary>
[Collection(TypePropertyCacheCollection.Name)]
public class TypePropertyCacheTests
{
    private static readonly ValidationKeyDefinition Limit = ValidationKeyDefinition.Create("probe.cache",
        new ValidationParameter("max", ParameterType.Integer),
        new ValidationParameter("field", ParameterType.String));

    private static int MissesDuring(Action action)
    {
        var before = TypePropertyCache.ReflectionCount;
        action();
        return TypePropertyCache.ReflectionCount - before;
    }

    [Fact]
    public void ManyMessagesFromOneAnonymousType_ReflectOnce()
    {
        var misses = MissesDuring(() =>
        {
            for (var i = 0; i < 1_000; i++)
                ValidationMessage.Create(Limit, new { max = i, field = "x", cacheProbeOnce = true });
        });

        Assert.Equal(1, misses);
    }

    [Fact]
    public void SecondLookup_ReturnsTheCachedArray()
    {
        var type = new { cacheProbeSame = 1 }.GetType();

        Assert.Same(TypePropertyCache.GetReadableProperties(type), TypePropertyCache.GetReadableProperties(type));
    }

    [Fact]
    public void Cache_KeepsTheOriginalFiltering()
    {
        var type = typeof(MixedProperties);
        var expected = type.GetProperties().Where(p => p.CanRead && p.GetIndexParameters().Length == 0);

        Assert.Equal(expected, TypePropertyCache.GetReadableProperties(type));
        Assert.Equal(type.GetProperties().Length, TypePropertyCache.GetPublicPropertyCount(type));
        Assert.Equal(["Readable", "Shared"], TypePropertyCache.GetReadableProperties(type).Select(p => p.Name).Order());
    }

    [Fact]
    public void RejectedMessages_ReflectOnceAndReportTheUnfilteredCount()
    {
        var errors = new List<ArgumentException>();
        var misses = MissesDuring(() =>
        {
            for (var i = 0; i < 3; i++)
                errors.Add(Assert.Throws<ArgumentException>(() => ValidationMessage.Create(Limit, new UnmatchedProperties())));
        });

        Assert.Equal(1, misses);
        Assert.All(errors, error => Assert.Contains("Received 2 parameters.", error.Message));
    }

    private static object Tagged<T>(int max, T tag) => new { max, field = "parallel", parallelTag = tag };

    private static readonly Func<int, object>[] ParallelShapes =
    [
        i => Tagged(i, i), i => Tagged(i, (long)i), i => Tagged(i, (short)1), i => Tagged(i, (byte)1),
        i => Tagged(i, (sbyte)1), i => Tagged(i, (ushort)1), i => Tagged(i, 1u), i => Tagged(i, 1ul),
        i => Tagged(i, 1.5), i => Tagged(i, 1.5f), i => Tagged(i, 1.5m), i => Tagged(i, true),
        i => Tagged(i, 'c'), i => Tagged(i, "s"), i => Tagged(i, Guid.Empty), i => Tagged(i, DateTime.MinValue),
        i => Tagged(i, DateOnly.MinValue), i => Tagged(i, TimeOnly.MinValue), i => Tagged(i, TimeSpan.Zero),
        i => Tagged(i, DayOfWeek.Monday), i => Tagged(i, new Version(1, 0)), i => Tagged(i, (1, 2)),
        i => Tagged(i, (1, "two")), i => Tagged(i, new Uri("https://example.org")),
    ];

    [Fact]
    public void ConcurrentCreation_ReflectsOncePerTypeAndResolvesEveryMessage()
    {
        const int Messages = 24_000;
        var wrong = new System.Collections.Concurrent.ConcurrentBag<int>();

        var misses = MissesDuring(() => Parallel.For(0, Messages, i =>
        {
            var message = ValidationMessage.Create(Limit, ParallelShapes[i % ParallelShapes.Length](i));
            var expected = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (message.Parameters is not [var max, "parallel"] || max != expected)
                wrong.Add(i);
        }));

        Assert.Empty(wrong);
        Assert.Equal(ParallelShapes.Length, misses);
    }

    private sealed class MixedProperties
    {
        public static int Shared => 1;

        public int Readable { get; } = 1;

        public int WriteOnly
        {
            set => _ = value;
        }

        public int this[int index] => index;
    }

    private sealed class UnmatchedProperties
    {
        public int Unrelated { get; } = 1;

        public string this[string key] => key;
    }
}
