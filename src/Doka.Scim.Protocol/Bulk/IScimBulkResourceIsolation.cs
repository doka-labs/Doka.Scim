namespace Doka.Scim.Protocol.Bulk;

/// <summary>Identifies the actual physical context and resource effects of a scoped write service.</summary>
[PublicAPI]
public interface IScimBulkResourceIsolation
{
    /// <summary>Checks two actual scoped services and the exact commands for independent execution.</summary>
    bool CanExecutePair(
        ScimBulkCommand command,
        IScimBulkResourceIsolation other,
        ScimBulkCommand otherCommand
    );

    /// <summary>
    ///     Checks the original and both dispatch writers and any inventory-dependent effects under the active host
    ///     guard.
    /// </summary>
    Task<bool> CanExecuteScopedPairAsync(
        string tenantId,
        string sourceId,
        ScimBulkCommand first,
        IScimBulkResourceIsolation firstWriter,
        ScimBulkCommand second,
        IScimBulkResourceIsolation secondWriter,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(firstWriter);
        ArgumentNullException.ThrowIfNull(secondWriter);
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(
            firstWriter.CanExecutePair(first, secondWriter, second)
            && CanExecutePair(first, secondWriter, second)
            && CanExecutePair(second, firstWriter, first));
    }
}
