using BenchmarkDotNet.Attributes;
using JV.ResultUtilities.Extensions;

namespace JV.ResultUtilities.Benchmarks;

/// <summary>
/// TraverseAllAsync over 100 items, with transforms that complete synchronously and transforms that yield.
/// </summary>
[MemoryDiagnoser]
[Config(typeof(RuntimeAsyncConfig))]
public class TraverseBenchmarks
{
    private readonly int[] _items = Enumerable.Range(0, 100).ToArray();

    [GlobalSetup]
    public void Setup() => RuntimeAsyncConfig.VerifyLibraryMode();

    [Benchmark]
    public Task<Result<IEnumerable<int>>> TraverseAllAsyncCompleted() =>
        _items.TraverseAllAsync(item => Task.FromResult(Result.Ok(item * 2)));

    [Benchmark]
    public Task<Result<IEnumerable<int>>> TraverseAllAsyncYielding() =>
        _items.TraverseAllAsync(async item =>
        {
            await Task.Yield();
            return Result.Ok(item * 2);
        });
}
