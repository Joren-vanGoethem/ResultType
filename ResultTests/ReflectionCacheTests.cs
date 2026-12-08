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

    private static readonly ValidationKeyDefinition Limit = ValidationKeyDefinition.Create("probe.limit2",
        new ValidationParameter("max", ParameterType.Integer),
        new ValidationParameter("field", ParameterType.String));

    public static TheoryData<object, string[]> AcceptedInputs => new()
    {
        { new { min = 1, max = 5, label = "x" }, ["1", "5", "x"] },              // anonymous, all named
        { new { label = "x", min = 1 }, ["1", "10", "x"] },                      // anonymous, other order, default filled
        { new { min = 1, extra = true }, ["1", "10", "n/a"] },                   // anonymous, surplus property ignored
        { new Dictionary<string, object> { ["min"] = 1, ["max"] = 5 }, ["1", "5", "n/a"] },
        { new object[] { 1, 5, "x" }, ["1", "5", "x"] },
        { 3, ["3", "10", "n/a"] },                                               // single int
        { 3m, ["3", "10", "n/a"] },                                              // single decimal
        { "7", ["7", "10", "n/a"] },                                             // single string
        { new List<object> { 1, 5, "x" }, ["1", "5", "x"] },                     // other enumerable, positional
        { new NumberedSequence("7", 1, 2), ["7", "10", "n/a"] },                 // other enumerable, count mismatch: single value
    };

    [Theory]
    [MemberData(nameof(AcceptedInputs))]
    public void Create_ResolvesEveryInputShape(object input, string[] expected)
    {
        var message = ValidationMessage.Create(Range, input);

        Assert.Equal(expected, message.Parameters);
        Assert.Equal(expected, Range.FormatParameters(input));
        Assert.Equal(["min", "max", "label"], message.NamedParameters.Keys);
        Assert.Equal(Range.ResolveParameterValues(input), message.NamedParameters.Values);
    }

    [Fact]
    public void Create_EnumerableWithCountMismatch_ResolvesFromItsProperties()
    {
        var input = new NamedSequence { max = 4, field = "bag" };

        var message = ValidationMessage.Create(Limit, input);

        Assert.Equal(["4", "bag"], message.Parameters);
        Assert.Equal(["4", "bag"], Limit.FormatParameters(input));
        Assert.Equal(4, message.NamedParameters["max"]);
    }

    [Fact]
    public void Create_OneShotEnumerable_IsEnumeratedOnce()
    {
        var message = ValidationMessage.Create(Limit, new OneShotSequence(3, "once"));

        Assert.Equal(["3", "once"], message.Parameters);
        Assert.Equal(["3", "once"], Limit.FormatParameters(new OneShotSequence(3, "once")));
        Assert.Equal([3, "once"], Limit.ResolveParameterValues(new OneShotSequence(3, "once")));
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

    public static TheoryData<object, int> RejectedInputs => new()
    {
        { new { max = 5 }, 1 },                                                  // anonymous, required missing
        { new { min = "abc", max = 5 }, 2 },                                     // anonymous, wrong type
        { new object[] { 1, 5 }, 2 },                                            // object[], wrong count
        { new Dictionary<string, object> { ["max"] = 5 }, 1 },                   // dictionary, required missing
        // The count covers every public property, including the indexer and the write-only one.
        { new IndexedValue(), 3 },
    };

    [Theory]
    [MemberData(nameof(RejectedInputs))]
    public void Create_RejectsWithTheSameMessage(object input, int receivedCount)
    {
        var error = Assert.Throws<ArgumentException>(() => ValidationMessage.Create(Range, input));

        Assert.Equal(string.Format(RangeMismatch, receivedCount), error.Message);
        Assert.Equal("parameters", error.ParamName);
    }

    [Fact]
    public void ResolveParameterValues_StillValidatesWhenCalledDirectly()
    {
        var error = Assert.Throws<ArgumentException>(() => Range.ResolveParameterValues(new { max = 5 }));

        Assert.Equal("Parameters do not match the required definition (Parameter 'parameters')", error.Message);
    }

    /// <summary>Yields its items, and formats as a number, so a count mismatch can fall back to the value itself.</summary>
    private sealed class NumberedSequence(string text, params object[] items) : System.Collections.IEnumerable
    {
        public System.Collections.IEnumerator GetEnumerator() => items.GetEnumerator();

        public override string ToString() => text;
    }

    /// <summary>Yields nothing, so parameters can only come from its properties.</summary>
    private sealed class NamedSequence : System.Collections.IEnumerable
    {
        public int max { get; init; }

        public string field { get; init; } = "";

        public System.Collections.IEnumerator GetEnumerator() => Array.Empty<object>().GetEnumerator();
    }

    /// <summary>A stream-like sequence: a second enumeration fails.</summary>
    private sealed class OneShotSequence(params object[] items) : System.Collections.IEnumerable
    {
        private bool _enumerated;

        public System.Collections.IEnumerator GetEnumerator()
        {
            if (_enumerated)
                throw new InvalidOperationException("OneShotSequence was enumerated twice.");

            _enumerated = true;
            return items.GetEnumerator();
        }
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

        // Readable and static are kept; the write-only property and the indexer are not.
        Assert.Equal(["Readable", "Shared"], TypePropertyCache.GetReadableProperties(type).Select(p => p.Name).Order());
        // Shared, Readable, WriteOnly and the indexer (Item).
        Assert.Equal(4, TypePropertyCache.GetPublicPropertyCount(type));
    }

    [Fact]
    public void ParameterTypeFromCollectibleContext_CanStillBeUnloaded()
    {
        var context = UseTypeFromCollectibleContext();

        for (var attempt = 0; attempt < 10 && context.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(context.IsAlive, "The property cache kept a collectible AssemblyLoadContext alive.");
    }

    /// <summary>
    /// Loads a second copy of this test assembly into a collectible context, builds a message from an
    /// instance of its <see cref="UnloadProbeParameters"/>, then starts the unload. Kept out of line so no
    /// local in the caller still points at the context, the type or the instance.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference UseTypeFromCollectibleContext()
    {
        var context = new System.Runtime.Loader.AssemblyLoadContext("reflection-cache-unload", isCollectible: true);
        using (var image = File.OpenRead(typeof(UnloadProbeParameters).Assembly.Location))
        {
            var copy = context.LoadFromStream(image);
            var probeType = copy.GetType(typeof(UnloadProbeParameters).FullName!, throwOnError: true)!;
            Assert.NotEqual(typeof(UnloadProbeParameters), probeType);

            var message = ValidationMessage.Create(Limit, Activator.CreateInstance(probeType));
            Assert.Equal(["8", "unload"], message.Parameters);
        }

        context.Unload();
        return new WeakReference(context);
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

/// <summary>
/// Parameter object for <see cref="TypePropertyCacheTests.ParameterTypeFromCollectibleContext_CanStillBeUnloaded"/>,
/// which loads it from a second, collectible copy of this assembly. Only that test may use it.
/// </summary>
public sealed class UnloadProbeParameters
{
    public int max { get; } = 8;

    public string field { get; } = "unload";
}
