namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Reports work of the host that a scoped write service would otherwise have to join.</summary>
/// <remarks>
///     A SCIM write commits in a unit of work of its own. A request that arrives while the host holds a
///     transaction, or has unsaved changes on the context the write service uses, is refused before it starts.
/// </remarks>
[PublicAPI]
public interface IScimHostUnitOfWork
{
    /// <summary>Gets whether the service's context or the calling flow carries a transaction of the host.</summary>
    bool HasTransaction { get; }

    /// <summary>Gets whether the service's context holds changes of the host that are not saved yet.</summary>
    bool HasPendingChanges { get; }
}
