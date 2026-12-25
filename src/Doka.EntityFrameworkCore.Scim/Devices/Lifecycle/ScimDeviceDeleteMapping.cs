namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimDeviceDeleteMapping<TContext> : IScimResourceMapping<TContext>
    where TContext : DbContext
{
    private readonly Func<TContext, ScimDeviceDeleteIntent, CancellationToken, Task<ScimDeviceDeleteAssessment?>>
        _evaluate;

    private readonly ScimDeviceDeleteTarget _route;

    public ScimDeviceDeleteMapping(
        ScimDeviceDeleteTarget route,
        Func<TContext, ScimDeviceDeleteIntent, CancellationToken, Task<ScimDeviceDeleteAssessment?>> evaluate
    )
    {
        _route = route;
        _evaluate = evaluate;
    }

    public async Task StageAsync(
        TContext context,
        ScimProvisioningScope scope,
        ScimResourceChange change,
        CancellationToken cancellationToken
    )
    {
        if (change.After is not null
            || change.Before is null
            || !change.Type.MatchesCollection(_route.ResourceType, _route.ResourceEndpoint, _route.SchemaId)
            || scope.TenantId != _route.Tenant
            || scope.SourceId != _route.Source)
        {
            return;
        }

        var id = change
            .Before
            .Resource
            .GetProperty(ScimAttributeNames.Id)
            .GetRequiredString();

        var journal = context
            .ChangeTracker
            .Entries<ScimJournalEntry>()
            .Single(entry => entry.State == EntityState.Added
                && entry.Entity.ResourceId == id
                && entry.Entity.Operation == "delete"
                && entry.Entity.TenantId == _route.Tenant
                && entry.Entity.SourceId == _route.Source)
            .Entity;

        var intent = new ScimDeviceDeleteIntent(_route, id, journal.Revision, journal.OperationId);
        var decision = await _evaluate(context, intent, cancellationToken)
            .ConfigureAwait(false);

        var session = context.GetService<ScimCreateSession>();
        if (decision is null
            || decision.Disposition == ScimDeviceDeleteDisposition.Unassessed)
        {
            session.RecordDeviceDecision(
                journal,
                new ScimJournalMappingLink(
                    "device-unassessed",
                    journal.OperationId,
                    _route.Target,
                    _route.Mapping,
                    _route.Generation) { Service = _route.Service });

            return;
        }

        RecordDecision(session, journal, intent, decision);
        if (decision.Disposition != ScimDeviceDeleteDisposition.RequiresBackend)
        {
            return;
        }

        var payload = JsonSerializer.SerializeToElement(
            new
            {
                service = _route.Service,
                binding = decision.BindingId,
                revision = decision.BindingRevision,
                evidence = decision.EvidenceId,
            });

        await Route(_route)
            .StageAsync(
                context,
                id,
                journal.Revision,
                journal.OperationId,
                true,
                new ScimDeliveryCause(change.Operation, change.PreviousRevision, string.Empty),
                null,
                payload,
                journal.ChangedUtcTicks,
                ScimTargetImpact.Revoke,
                [],
                null,
                null,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Verifies that the policy proof identifies this deletion and binding, and records its
    /// decision.</summary>
    private void RecordDecision(
        ScimCreateSession session,
        ScimJournalEntry journal,
        ScimDeviceDeleteIntent intent,
        ScimDeviceDeleteAssessment decision
    )
    {
        if (decision.Intent != intent
            || !Enum.IsDefined(decision.Disposition)
            || decision.BindingId == Guid.Empty
            || decision.BindingRevision < 1
            || decision.EvidenceId == Guid.Empty)
        {
            throw new InvalidOperationException("The device policy proof does not identify this deletion and binding.");
        }

        var kind = decision.Disposition switch
        {
            ScimDeviceDeleteDisposition.WithdrawnLocally => "device-local-withdrawal",
            ScimDeviceDeleteDisposition.NoFurtherEffect => "device-no-further-effect",
            ScimDeviceDeleteDisposition.RequiresBackend => "device-pending-withdrawal",
            ScimDeviceDeleteDisposition.Unassessed => throw new InvalidOperationException(
                "Unknown device policy result."),
            _ => throw new InvalidOperationException("Unknown device policy result."),
        };

        session.RecordDeviceDecision(
            journal,
            new ScimJournalMappingLink(
                kind,
                decision.EvidenceId.ToString("N"),
                _route.Target,
                _route.Mapping,
                _route.Generation)
            {
                Service = _route.Service,
                BindingId = decision.BindingId,
                BindingRevision = decision.BindingRevision,
            });
    }

    internal static ScimDeliveryRoute Route(
        ScimDeviceDeleteTarget target
    ) => new(
        target.Tenant,
        target.Source,
        target.Target,
        target.Mapping,
        target.Generation,
        target.ResourceType,
        DeviceService: target.Service)
    {
        CollectionKey = ScimDeliveryRoute.CollectionKeyFor(
            target.ResourceType,
            target.ResourceEndpoint,
            target.SchemaId),
    };
}
