namespace Doka.Scim.Protocol.Bulk;

/// <summary>Acquires capacity and executes qualified pairs through isolated resource pipelines.</summary>
[PublicAPI]
public interface IScimBulkExecution
{
    // WHY: Measured with benchmarks/Doka.Scim.Benchmarks (AwaitAllocationBenchmarks): a result that completes
    // synchronously allocates 72 B as Task and none as ValueTask, while a suspended call allocates more as ValueTask. A
    // Bulk request enters for its operations, and the local coordinator completes synchronously whenever a permit is
    // free.
    /// <summary>Obtains capacity for sequential work. A serial reservation may already cover this work.</summary>
    ValueTask<IAsyncDisposable?> EnterAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Checks an identifiable target before disclosing a pre-dispatch validation failure.</summary>
    Task EnsureAccessAsync(
        ScimBulkCommand command,
        CancellationToken cancellationToken
    );

    /// <summary>Attempts to execute adjacent independent operations. Null means neither was started.</summary>
    Task<ScimBulkPair?> TryExecutePairAsync(
        ScimBulkCommand first,
        ScimBulkCommand second,
        CancellationToken cancellationToken
    );
}
