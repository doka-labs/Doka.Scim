namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    /// <summary>
    ///     Derives the verifier of a submitted password before the write transaction starts; returns nothing when the
    ///     update assigns no password.
    /// </summary>
    /// <remarks>
    ///     WHY: A derivation takes tens of milliseconds and may wait for capacity. Inside the write transaction it
    ///     would hold the row locks of the resource for that time. A first pass that stores nothing runs the
    ///     authorization, the precondition and the validation, so a request that fails them causes no derivation. The
    ///     write transaction repeats these checks on the state it locks and reuses the verifier, also when it runs
    ///     more than once.
    /// </remarks>
    private async Task<ScimPreparedCredentialChange?> PrepareUpdatePasswordAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        ScimWriteGuard? guard,
        ScimResourceInput? replacement,
        string operation,
        ImmutableArray<ScimPatchOperation> publicationPatch,
        CancellationToken cancellationToken
    )
    {
        if (!AssignsPassword(type, replacement, publicationPatch))
        {
            return null;
        }

        var session = _context.GetService<ScimCreateSession>();
        RequireAsyncUpdateTarget(session, type, id, operation);
        var pending = await RunBesideQueuedAsync(() => RunObservationAsync(
                scope,
                (active, unitCancellationToken) => StageInTextOrderAsync(
                    active,
                    (current, stageCancellationToken) => new UpdateRun(
                        this,
                        scope,
                        type,
                        id,
                        guard,
                        replacement,
                        operation,
                        publicationPatch,
                        current).ReadPasswordAsync(stageCancellationToken),
                    unitCancellationToken),
                cancellationToken))
            .ConfigureAwait(false);

        return pending is null
            ? null
            : await _credentials
                .PrepareAsync(scope, type, pending.Credentials, pending.Fields, cancellationToken)
                .ConfigureAwait(false);
    }

    /// <summary>Runs a unit that prepares a queued operation without being the unit that completes it.</summary>
    private async Task<TResult> RunBesideQueuedAsync<TResult>(
        Func<Task<TResult>> unit
    )
    {
        var session = _context.GetService<ScimCreateSession>();
        var queued = session.AsyncExecution;
        try
        {
            // WHY: The queued operation is completed by the unit that stores its resource. A preparing unit that kept
            // the binding would be refused, or would complete the operation too early.
            session.AsyncExecution = null;
            return await unit()
                .ConfigureAwait(false);
        }
        finally
        {
            session.AsyncExecution = queued;
        }
    }

    private static bool AssignsPassword(
        ScimResourceTypeDefinition type,
        ScimResourceInput? replacement,
        ImmutableArray<ScimPatchOperation> patch
    ) => IsUser(type)
        && (replacement is not null
            ? HasAssignedInput(replacement.GetWriteOnlyValues(), "/" + ScimAttributeNames.Password)
            : !patch.IsDefaultOrEmpty
            && patch.Any(operation => operation.Assignments.Any(assignment
                => assignment.Path.SchemaId == type.BaseSchema.Id
                && assignment.Path.Parent.Name == ScimAttributeNames.Password
                && assignment.Value.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))));
}
