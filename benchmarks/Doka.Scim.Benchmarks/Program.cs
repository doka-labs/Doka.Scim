using Doka.Scim.Benchmarks;

BenchmarkSwitcher
    .FromAssembly(typeof(AwaitAllocationBenchmarks).Assembly)
    .Run(args);
