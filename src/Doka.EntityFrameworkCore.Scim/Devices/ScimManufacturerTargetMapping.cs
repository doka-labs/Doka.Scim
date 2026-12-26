namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Guards an identifier-dependent device mapping with host-authorized resolution in the current
/// transaction.</summary>
/// <remarks>Register as IScimResourceMapping for the shared or enlisted context. For independent services, stage the
/// durable obligation here;
/// the receiver must check the same binding and current authorization before applying its effect.</remarks>
[PublicAPI]
public abstract class ScimManufacturerTargetMapping<TContext> : IScimResourceMapping<TContext>
    where TContext : DbContext
{
    private readonly long _generation;
    private readonly string _mapping;
    private readonly string _service;
    private readonly string _source;
    private readonly string _target;
    private readonly string _tenant;

    /// <summary>Registers the authorized source inventory, service and versioned target mapping.</summary>
    protected ScimManufacturerTargetMapping(
        string tenant,
        string source,
        string service,
        string target,
        string mapping,
        long generation
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenant);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(service);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(mapping);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(generation);
        (_tenant, _source, _service, _target, _mapping, _generation) =
            (tenant, source, service, target, mapping, generation);
    }

    /// <inheritdoc />
    public async Task StageAsync(
        TContext context,
        ScimProvisioningScope scope,
        ScimResourceChange change,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(change);
        if (scope.TenantId != _tenant
            || scope.SourceId != _source
            || change.Type.BaseSchema.Id != ScimDeviceSchemas.Device.Id)
        {
            return;
        }

        var state = change.After
            ?? change.Before ?? throw new InvalidOperationException("The device change is unavailable.");

        var id = state
            .Resource
            .GetProperty(ScimAttributeNames.Id)
            .GetRequiredString();

        var intent = new ScimManufacturerTargetIntent(
            _tenant,
            _source,
            id,
            change.After?.Revision ?? checked(state.Revision + 1),
            change.After is null,
            _service,
            _target,
            _mapping,
            _generation);

        var previous = change.Before is null
            ? null
            : ScimDeviceCredentialStore.ForOrdinaryConsumers(change.Type, change.Before);

        var current = change.After is null
            ? null
            : ScimDeviceCredentialStore.ForOrdinaryConsumers(change.Type, change.After);

        if (!RequiresEffect(previous, current))
        {
            return;
        }

        var bindings = await ResolveAsync(context, scope, intent, previous, current, cancellationToken)
            .ConfigureAwait(false);

        if (bindings is not [{ } proof]
            || proof.Intent != intent
            || proof.Binding == Guid.Empty
            || proof.BindingRevision < 1
            || proof.AuthorizationEvidence == Guid.Empty)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                null,
                "The device service mapping has no unique authorized target.");
        }

        var visible = change with
        {
            Before = previous,
            After = current,
        };

        await StageEffectAsync(context, proof, visible, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Returns whether this change requires the configured service effect. Inputs exclude protected
    /// credentials.</summary>
    protected abstract bool RequiresEffect(
        ScimResourceSnapshot? before,
        ScimResourceSnapshot? after
    );

    /// <summary>Resolves all applicable bindings across the relevant source inventories using current host rights.
    /// The host must fence concurrent changes until commit and retain the evidence underlying a unique or explicitly
    /// aggregated decision.</summary>
    protected abstract Task<IReadOnlyList<ScimManufacturerTargetProof>> ResolveAsync(
        TContext context,
        ScimProvisioningScope scope,
        ScimManufacturerTargetIntent intent,
        ScimResourceSnapshot? before,
        ScimResourceSnapshot? after,
        CancellationToken cancellationToken
    );

    /// <summary>Stages reversible work for the proven target. Use the independent delivery contract for external
    /// effects. The states of the change exclude protected credentials.</summary>
    protected abstract Task StageEffectAsync(
        TContext context,
        ScimManufacturerTargetProof proof,
        ScimResourceChange change,
        CancellationToken cancellationToken
    );
}
