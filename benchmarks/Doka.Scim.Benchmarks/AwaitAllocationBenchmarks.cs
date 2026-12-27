namespace Doka.Scim.Benchmarks;

/// <summary>
/// Measures the heap allocations of awaiting an async method that returns <see cref="Task" /> or
/// <see cref="ValueTask" />, for each result shape the library declares, when the method completes
/// synchronously and when it completes after a real suspension.
/// </summary>
/// <remarks>
/// The benchmark methods themselves return a non-generic <see cref="Task" />, so a synchronous run of the
/// outer method adds no allocation of its own and the measured bytes belong to the inner call.
/// </remarks>
[MemoryDiagnoser]
[ShortRunJob]
public class AwaitAllocationBenchmarks
{
    private static readonly object s_reference = new();

    // WHY: BenchmarkDotNet assigns each parameter value through reflection before a run.
    /// <summary>Gets or sets whether the inner method suspends once before it completes.</summary>
    [Params(false, true)]
    [UsedImplicitly(ImplicitUseKindFlags.Assign)]
    public bool Suspends { get; set; }

    [Benchmark]
    public async Task TaskWithoutResult() => await WithoutResultAsTask();

    [Benchmark]
    public async Task ValueTaskWithoutResult() => await WithoutResultAsValueTask();

    [Benchmark]
    public async Task TaskBoolean() => _ = await BooleanAsTask();

    [Benchmark]
    public async Task ValueTaskBoolean() => _ = await BooleanAsValueTask();

    [Benchmark]
    public async Task TaskReference() => _ = await ReferenceAsTask(s_reference);

    [Benchmark]
    public async Task ValueTaskReference() => _ = await ReferenceAsValueTask(s_reference);

    [Benchmark]
    public async Task TaskNullReference() => _ = await ReferenceAsTask(null);

    [Benchmark]
    public async Task ValueTaskNullReference() => _ = await ReferenceAsValueTask(null);

    [Benchmark]
    public async Task TaskNullableStruct() => _ = await InstantAsTask(DateTimeOffset.UnixEpoch);

    [Benchmark]
    public async Task ValueTaskNullableStruct() => _ = await InstantAsValueTask(DateTimeOffset.UnixEpoch);

    [Benchmark]
    public async Task TaskNullNullableStruct() => _ = await InstantAsTask(null);

    [Benchmark]
    public async Task ValueTaskNullNullableStruct() => _ = await InstantAsValueTask(null);

    [Benchmark]
    public async Task TaskTuple() => _ = await TupleAsTask();

    [Benchmark]
    public async Task ValueTaskTuple() => _ = await TupleAsValueTask();

    [Benchmark]
    public async Task TaskAssignedAttributes() => _ = await AttributesAsTask();

    [Benchmark]
    public async Task ValueTaskAssignedAttributes() => _ = await AttributesAsValueTask();

    private async Task WithoutResultAsTask()
    {
        if (Suspends)
        {
            await Task.Yield();
        }
    }

    private async ValueTask WithoutResultAsValueTask()
    {
        if (Suspends)
        {
            await Task.Yield();
        }
    }

    private async Task<bool> BooleanAsTask()
    {
        if (Suspends)
        {
            await Task.Yield();
        }

        return true;
    }

    private async ValueTask<bool> BooleanAsValueTask()
    {
        if (Suspends)
        {
            await Task.Yield();
        }

        return true;
    }

    private async Task<object?> ReferenceAsTask(
        object? value
    )
    {
        if (Suspends)
        {
            await Task.Yield();
        }

        return value;
    }

    private async ValueTask<object?> ReferenceAsValueTask(
        object? value
    )
    {
        if (Suspends)
        {
            await Task.Yield();
        }

        return value;
    }

    private async Task<DateTimeOffset?> InstantAsTask(
        DateTimeOffset? value
    )
    {
        if (Suspends)
        {
            await Task.Yield();
        }

        return value;
    }

    private async ValueTask<DateTimeOffset?> InstantAsValueTask(
        DateTimeOffset? value
    )
    {
        if (Suspends)
        {
            await Task.Yield();
        }

        return value;
    }

    private async Task<(long Position, bool Backward)> TupleAsTask()
    {
        if (Suspends)
        {
            await Task.Yield();
        }

        return (42, true);
    }

    private async ValueTask<(long Position, bool Backward)> TupleAsValueTask()
    {
        if (Suspends)
        {
            await Task.Yield();
        }

        return (42, true);
    }

    private async Task<(JsonElement Fields, ImmutableArray<ScimWriteOnlyInput> Private, bool Generated)>
        AttributesAsTask()
    {
        if (Suspends)
        {
            await Task.Yield();
        }

        return (default, [], true);
    }

    private async ValueTask<(JsonElement Fields, ImmutableArray<ScimWriteOnlyInput> Private, bool Generated)>
        AttributesAsValueTask()
    {
        if (Suspends)
        {
            await Task.Yield();
        }

        return (default, [], true);
    }
}
