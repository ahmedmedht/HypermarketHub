using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using Inventory.Domain;
using Sales.Domain;

BenchmarkSwitcher.FromAssembly(typeof(InventoryBenchmarks).Assembly).Run(args);

[MemoryDiagnoser]
public class InventoryBenchmarks
{
    private Product product = null!;
    [GlobalSetup]
    public void Setup() { product = Product.Create("123456", "Milk", "Dairy", 55); product.Adjust(1000); }

    // Returns to the same stock on every operation, including warmup iterations.
    [Benchmark]
    public void ReserveAndRestore() { product.Reserve(1); product.Adjust(1); }

    [Benchmark]
    public DateTimeOffset CalculateRetry() => RetrySchedule.Next(8, DateTimeOffset.UnixEpoch, .5);
}
