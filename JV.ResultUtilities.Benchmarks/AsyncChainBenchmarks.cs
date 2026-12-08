using BenchmarkDotNet.Attributes;
using JV.ResultUtilities.Extensions;

namespace JV.ResultUtilities.Benchmarks;

/// <summary>
/// A MapAsync → BindAsync → DoAsync chain, once with delegates that return completed tasks and
/// once with delegates that yield, so every await in the library actually suspends.
/// </summary>
[MemoryDiagnoser]
[Config(typeof(RuntimeAsyncConfig))]
public class AsyncChainBenchmarks
{
    [GlobalSetup]
    public void Setup() => RuntimeAsyncConfig.VerifyLibraryMode();

    [Benchmark]
    public Task<Result<int>> ChainCompleted() =>
        Task.FromResult(Result.Ok(1))
            .MapAsync(x => Task.FromResult(x + 1))
            .BindAsync(x => Task.FromResult(Result.Ok(x * 2)))
            .DoAsync(_ => Task.CompletedTask);

    [Benchmark]
    public Task<Result<int>> ChainYielding() =>
        Task.FromResult(Result.Ok(1))
            .MapAsync(async x =>
            {
                await Task.Yield();
                return x + 1;
            })
            .BindAsync(async x =>
            {
                await Task.Yield();
                return Result.Ok(x * 2);
            })
            .DoAsync(async _ => await Task.Yield());
}
