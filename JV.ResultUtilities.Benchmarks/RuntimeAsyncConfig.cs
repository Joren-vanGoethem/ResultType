using System.Runtime.CompilerServices;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;

namespace JV.ResultUtilities.Benchmarks;

/// <summary>
/// Runs every benchmark twice: once against the library compiled with compiler-generated async
/// state machines, once against the library compiled with .NET 11 runtime async.
/// </summary>
public sealed class RuntimeAsyncConfig : ManualConfig
{
    private const string ExpectedModeVariable = "JV_BENCH_RUNTIME_ASYNC";

    public RuntimeAsyncConfig()
    {
        AddJob(CreateJob("StateMachine", runtimeAsync: false).AsBaseline());
        AddJob(CreateJob("RuntimeAsync", runtimeAsync: true));
    }

    private static Job CreateJob(string id, bool runtimeAsync)
    {
        var value = runtimeAsync ? "true" : "false";
        return Job.Default
            .WithMsBuildArguments($"/p:RuntimeAsync={value}")
            .WithEnvironmentVariable(ExpectedModeVariable, value)
            .WithId(id);
    }

    /// <summary>
    /// Fails the run when the loaded library was not compiled the way the job asked for, so a stale
    /// or shared build output cannot silently measure the wrong variant.
    /// </summary>
    internal static void VerifyLibraryMode()
    {
        var expected = Environment.GetEnvironmentVariable(ExpectedModeVariable);
        if (expected is null)
            return;

        var stateMachines = typeof(Result).Assembly
            .GetTypes()
            .Count(type => typeof(IAsyncStateMachine).IsAssignableFrom(type));
        var actualRuntimeAsync = stateMachines == 0;

        Console.WriteLine($"// JV.ResultUtilities: {stateMachines} IAsyncStateMachine types (runtime async: {actualRuntimeAsync})");

        if (actualRuntimeAsync != bool.Parse(expected))
            throw new InvalidOperationException(
                $"Job expects runtime async = {expected}, but the loaded JV.ResultUtilities has {stateMachines} state machine types.");
    }
}
