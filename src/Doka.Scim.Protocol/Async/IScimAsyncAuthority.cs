namespace Doka.Scim.Protocol.Async;

/// <summary>
///     Trusted host authorization and cryptographic binding for delayed execution and historical results.
/// </summary>
[PublicAPI]
public interface IScimAsyncAuthority
{
    /// <summary>Identifies the caller for a protected result lookup.</summary>
    Task<ScimProvisioningScope?> IdentifyAsync(
        ClaimsPrincipal caller,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Authorizes the original creator's directory independently of the visibility of individual children.
    /// </summary>
    Task<bool> CanNavigateDirectoryAsync(
        ClaimsPrincipal caller,
        ScimProvisioningScope owner,
        string directory,
        CancellationToken cancellationToken
    ) => Task.FromResult(true);

    /// <summary>
    ///     Checks whether this historical child may be named by a link. Its content is authorized independently on GET.
    /// </summary>
    async Task<bool> CanNavigateChildAsync(
        ClaimsPrincipal caller,
        ScimProvisioningScope owner,
        ScimAsyncBatchEntry entry,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(entry);

        var current = await ResolveAsync(
                caller,
                entry.ResourceType,
                entry.Method,
                entry.SubjectId,
                true,
                cancellationToken)
            .ConfigureAwait(false);

        return current is not null
            && ScimAsyncRequests.Matches(current, owner, current.ResourceType)
            && current.ResourceType.Name == entry.ResourceType;
    }

    /// <summary>Restores the original principal from current host identity records before a worker can act.</summary>
    Task<ClaimsPrincipal?> RestoreAsync(
        ScimProvisioningScope original,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Supplies a completion signer only after the host has proved permanent denial of execution for the original
    ///     operation.
    /// </summary>
    /// <remarks>
    ///     The default confirms nothing. An operation whose caller is gone for good then stays pending without end and
    ///     receives no completion event, so a host that revokes access has to implement this method. Later parts of
    ///     the same Bulk request wait for it only until the retry lifetime ends.
    /// </remarks>
    Task<ScimAsyncGrant?> ConfirmExecutionDenialAsync(
        ScimProvisioningScope owner,
        string resourceType,
        string method,
        string subjectId,
        string transactionId,
        CancellationToken cancellationToken
    ) => Task.FromResult<ScimAsyncGrant?>(null);

    /// <summary>
    ///     Authorizes asynchronous use of the particular resource or its historical result for this caller.
    /// </summary>
    Task<ScimAsyncGrant?> ResolveAsync(
        ClaimsPrincipal caller,
        string resourceType,
        string method,
        string? resourceId,
        bool historicalResult,
        CancellationToken cancellationToken
    );
}
