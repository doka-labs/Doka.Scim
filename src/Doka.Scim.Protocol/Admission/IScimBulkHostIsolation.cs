namespace Doka.Scim.Protocol.Admission;

/// <summary>
///     Obtains an active host-side guard for concurrent authorization, connection routing, and effects outside the
///     SCIM writer.
/// </summary>
[PublicAPI]
public interface IScimBulkHostIsolation
{
    /// <summary>
    ///     Locks the two authorized host effects through commit and cleanup, or declines before either dispatch starts.
    /// </summary>
    /// <remarks>
    ///     The guard must keep both resources' manager assignments stable against competing writers during the proof
    ///     and both operations.
    /// </remarks>
    Task<IAsyncDisposable?> TryLockAsync(
        ClaimsPrincipal caller,
        string tenantId,
        string sourceId,
        ScimBulkCommand first,
        ScimBulkCommand second,
        CancellationToken cancellationToken
    );
}
