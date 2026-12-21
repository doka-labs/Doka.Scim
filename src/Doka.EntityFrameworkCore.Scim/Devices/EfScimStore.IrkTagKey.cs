namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    /// <summary>Commits the tenant's IRK tag key before a Device write that assigns an IRK.</summary>
    /// <remarks>
    ///     WHY: Two writers that create the first key of a tenant inside their own write units would each tag the IRK
    ///     with a different key, so the loser could not see the winner's claim and would fail without an answer. The
    ///     key is committed in a unit of its own, and a writer that loses the insert reads the winner's key, so the
    ///     write units only ever compare tags under one key.
    /// </remarks>
    private async Task EnsureIrkTagKeyAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceInput? input,
        ImmutableArray<ScimPatchOperation> patch,
        CancellationToken cancellationToken
    )
    {
        if (type.BaseSchema.Id != ScimDeviceSchemas.Device.Id
            || _devices.IndexKeys is not { } protection
            || !AssignsIrk(input, patch))
        {
            return;
        }

        var binding = ScimDeviceCredentialStore.IrkTagKeyBinding(scope.TenantId);
        if (await ScimIndexKeyEnvelopes
            .ExistsAsync(_context, binding, cancellationToken)
            .ConfigureAwait(false))
        {
            return;
        }

        try
        {
            await RunReplayableMutationAsync(
                    scope,
                    async _ =>
                    {
                        if (!await ScimIndexKeyEnvelopes
                            .ExistsAsync(_context, binding, cancellationToken)
                            .ConfigureAwait(false))
                        {
                            CryptographicOperations.ZeroMemory(
                                ScimIndexKeyEnvelopes.StageNewForUse(_context, protection, binding, 32));
                        }

                        return true;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (error is DbUpdateException or ScimProtocolException)
        {
            if (!await ScimIndexKeyEnvelopes
                .ExistsAsync(_context, binding, cancellationToken)
                .ConfigureAwait(false))
            {
                throw;
            }
        }
    }

    private static bool AssignsIrk(
        ScimResourceInput? input,
        ImmutableArray<ScimPatchOperation> patch
    ) => input
            ?.GetWriteOnlyValues()
            .Any(value => value.Path.EndsWith("/" + ScimAttributeNames.Irk, StringComparison.Ordinal))
        == true
        || (!patch.IsDefault
            && patch.Any(operation => operation.Assignments.Any(assignment
                => assignment.Path.SchemaId == ScimDeviceCredentialStore.BluetoothSchema)));
}
