namespace Doka.Scim.Protocol.Bulk;

/// <summary>Publishes a mutually dependent component together after all of its creates succeed.</summary>
[PublicAPI]
public interface IScimBulkCycleStore
{
    /// <summary>Runs the normal resource, mapping, journal and transaction rules for the entire component.</summary>
    Task<IReadOnlyList<ScimResourceSnapshot>> CreateCycleAsync(
        IReadOnlyList<ScimBulkCreate> creates,
        CancellationToken cancellationToken
    );
}
