namespace Doka.EntityFrameworkCore.Scim.Specification;

internal sealed partial class ScimFdoDeliveryLab
{
    /// <summary>
    ///     Adds transfers of the same route that carry an envelope until the deadline. An open one has a delivery
    ///     message that can still continue; every other one has no message.
    /// </summary>
    internal Task AddTransfersAsync(
        int count,
        DateTimeOffset expires,
        bool open = false
    ) => AddRowsAsync(count, index => Transfer(index, expires), open);

    /// <summary>Adds transfers that the owner confirmed at the given time.</summary>
    internal Task AddConfirmedTransfersAsync(
        int count,
        DateTimeOffset ended
    ) => AddRowsAsync(
        count,
        index =>
        {
            var row = Transfer(index, ended);
            row.EndedTicks = row.ExpiresTicks;
            row.ConfirmedTicks = row.ExpiresTicks;
            row.Erase("confirmed");

            return row;
        },
        false);

    /// <summary>Makes the policy of this host the active one, in place of the one of an earlier generation.</summary>
    internal async Task ActivateAsync(
        long previousGeneration
    )
    {
        await using var activation = _host.CreateAsyncScope();
        var activated = await AdministrationDispatcher(activation.ServiceProvider)
            .ActivatePolicyAsync(
                Administrator,
                Settings.Delivery.PolicyRevision,
                (_, _, _, _) => true,
                previousGeneration,
                _cancellationToken);

        if (!activated)
        {
            throw new InvalidOperationException("The newer generation was not activated.");
        }
    }

    private async Task AddRowsAsync(
        int count,
        Func<int, ScimFdoTransferRecord> create,
        bool open
    )
    {
        await using var scope = _host.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<EfScimStore<Host>>();
        await store.RunMutationAsync(
            Scope,
            (session, _) =>
            {
                for (var index = 0; index < count; index++)
                {
                    var row = create(index);
                    session.Approve(store.Context.Add(row));
                    if (open)
                    {
                        session.Approve(store.Context.Add(OpenMessage(row)));
                    }
                }

                return Task.FromResult(true);
            },
            null,
            _cancellationToken);
    }

    private ScimFdoTransferRecord Transfer(
        int index,
        DateTimeOffset expires
    ) => new()
    {
        OperationId = Guid
            .NewGuid()
            .ToString(),
        Tenant = Scope.TenantId,
        Source = Scope.SourceId,
        Actor = Scope.ActorId,
        ResourceId = "device-" + index.ToString(CultureInfo.InvariantCulture),
        Owner = "fdo-owner",
        Mapping = "voucher",
        Pipeline = Route(Settings)
            .Pipeline,
        Generation = Settings.Generation,
        AcceptedTicks = expires.UtcTicks,
        PolicyRevision = "1",

        // WHY: Distinct deadlines give every cleanup query the same order.
        ExpiresTicks = expires.UtcTicks - index,
        Envelope = [1],
        Revision = 1,
    };

    private ScimDeliveryMessage OpenMessage(
        ScimFdoTransferRecord transfer
    )
    {
        var route = ScimDeliveryRoute.From(
            Route(Settings)
                .Profile);

        return new ScimDeliveryMessage(
            id: Guid
                .NewGuid()
                .ToString("N"),
            destination: route.DestinationKey(),
            pipeline: route.PipelineKey(),
            stream: route.StreamKey(transfer.OperationId, null),
            tenant: transfer.Tenant,
            source: transfer.Source,
            target: transfer.Owner,
            resourceType: route.Kind,
            resourceId: transfer.ResourceId,
            mapping: transfer.Mapping,
            generation: transfer.Generation,
            sequence: 1,
            operationId: transfer.OperationId,
            deleted: false,
            fields: "[]",
            due: transfer.AcceptedTicks,
            created: transfer.AcceptedTicks)
        {
            CollectionKey = route.CollectionKey,
            State = ScimDeliveryState.Blocked,
            Payload = "{}",
        };
    }
}
