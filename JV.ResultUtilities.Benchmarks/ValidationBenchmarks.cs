using BenchmarkDotNet.Attributes;
using JV.ResultUtilities.Validation;

namespace JV.ResultUtilities.Benchmarks;

/// <summary>
/// AbstractValidator&lt;T&gt;.ValidateAsync (backed by ValidationPipeline&lt;T&gt;) with one sync rule and
/// three async rules that all pass, collecting all errors and in short-circuit mode.
/// </summary>
[MemoryDiagnoser]
[Config(typeof(RuntimeAsyncConfig))]
public class ValidationBenchmarks
{
    private readonly Order _order = new("ORD-1", 3, "alice@example.com");
    private readonly OrderValidator _collectAll = new() { ShortCircuit = false };
    private readonly OrderValidator _shortCircuit = new() { ShortCircuit = true };

    [GlobalSetup]
    public void Setup() => RuntimeAsyncConfig.VerifyLibraryMode();

    [Benchmark]
    public Task<Result<Order>> ValidateAsync() => _collectAll.ValidateAsync(_order);

    [Benchmark]
    public Task<Result<Order>> ValidateAsyncShortCircuit() => _shortCircuit.ValidateAsync(_order);

    public sealed record Order(string Id, int Quantity, string Email);

    private sealed class OrderValidator : AbstractValidator<Order>
    {
        private static readonly Task<bool> Passed = Task.FromResult(true);

        public OrderValidator()
        {
            RuleFor(order => order.Id).NotEmpty();
            RuleFor(order => order.Id).MustAsync(_ => Passed);
            RuleFor(order => order.Quantity).MustAsync(_ => Passed);
            RuleFor(order => order.Email).MustAsync(_ => Passed);
        }
    }
}
