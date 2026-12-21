namespace Doka.Scim.Protocol.Bulk;

/// <summary>Executes a resolved dependency component through one authorized atomic create operation.</summary>
[PublicAPI]
public interface IScimBulkCycleExecution
{
    /// <summary>Returns committed results in component order or throws a protocol failure after rollback.</summary>
    Task<IReadOnlyList<ScimBulkOutcome>> ExecuteCycleAsync(
        IReadOnlyList<ScimBulkCycleCommand> commands,
        CancellationToken cancellationToken
    );
}
