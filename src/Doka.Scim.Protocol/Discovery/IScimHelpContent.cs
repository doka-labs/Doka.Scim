namespace Doka.Scim.Protocol.Discovery;

/// <summary>Supplies the host's own sections of the generated help page, such as sign-in, contact or notes.</summary>
[PublicAPI]
public interface IScimHelpContent
{
    // WHY: Measured with benchmarks/Doka.Scim.Benchmarks (AwaitAllocationBenchmarks): a result that completes
    // synchronously allocates 72 B as Task and none as ValueTask, while a suspended call allocates more as ValueTask.
    // A host usually returns fixed sections that it chooses from the caller's claims without waiting.
    /// <summary>Returns the sections the caller may read, in the order the page shows them.</summary>
    /// <param name="caller">The caller of the help page; anonymous when the request carries no credentials.</param>
    /// <param name="access">
    ///     The caller's view of the service configuration, or null when the caller may not read it.
    /// </param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <remarks>The page shows the text as written; markup in it is encoded, not interpreted.</remarks>
    ValueTask<IReadOnlyList<ScimHelpSection>> GetSectionsAsync(
        ClaimsPrincipal caller,
        ScimDiscoveryAccess? access,
        CancellationToken cancellationToken
    );
}
