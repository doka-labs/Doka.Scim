# Benchmarks

The project `Doka.Scim.Benchmarks` measures with BenchmarkDotNet. No result is
a threshold of a test, a build or a release.

## Run settings

Build in Release and list the benchmarks:

```sh
dotnet build benchmarks/Doka.Scim.Benchmarks --configuration Release
dotnet run --project benchmarks/Doka.Scim.Benchmarks --configuration Release --no-build -- --list flat
```

Expected: the names of the benchmark methods, for example
`Doka.Scim.Benchmarks.AwaitAllocationBenchmarks.TaskWithoutResult`. Run them
with a filter:

```sh
dotnet run --project benchmarks/Doka.Scim.Benchmarks --configuration Release --no-build -- --filter '*AwaitAllocationBenchmarks*'
```

The class sets the short job of BenchmarkDotNet and its memory diagnoser.

## Feature families

| Class | Measures |
| --- | --- |
| `AwaitAllocationBenchmarks` | heap allocations of awaiting a method that returns `Task` or `ValueTask`, per result shape the library declares, for a synchronous completion and for one after a suspension |

## Measurement boundaries

- The benchmarks measure language and runtime behavior that a design choice of
  the library rests on. They call no SCIM endpoint and no database.
- The short job gives stable allocation numbers. Its times are too few for a
  comparison of small differences.
- A result holds for the machine, the runtime and the SDK it ran on.

## Exports and comparisons

BenchmarkDotNet writes its reports to `BenchmarkDotNet.Artifacts/results`
below the current directory. Choose another directory and add JSON for a
comparison of two commits:

```sh
dotnet run --project benchmarks/Doka.Scim.Benchmarks --configuration Release --no-build -- --filter '*' --exporters json --artifacts artifacts/benchmarks/before
```

Run both commits on the same machine with the same settings, one directly
after the other.
