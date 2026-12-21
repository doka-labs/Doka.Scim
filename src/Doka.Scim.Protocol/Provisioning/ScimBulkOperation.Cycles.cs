namespace Doka.Scim.Protocol.Provisioning;

internal static partial class ScimBulkOperation
{
    internal static async Task<IReadOnlyList<ScimBulkOutcome>> DispatchCycleAsync(
        ScimOperationContext context,
        IReadOnlyList<ScimBulkCycleCommand> commands,
        CancellationToken cancellationToken
    )
    {
        // WHY: Creates that refer to each other are one write, so they share one budget from their authorizations on.
        using var budget = ScimOperationBudget.StartWrite(context.Services, cancellationToken);
        try
        {
            return await DispatchCycleAsync(context, commands, budget)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException error) when (budget.GetTimeout(error) is ScimProtocolException timeout)
        {
            throw timeout;
        }
    }

    private static async Task<IReadOnlyList<ScimBulkOutcome>> DispatchCycleAsync(
        ScimOperationContext context,
        IReadOnlyList<ScimBulkCycleCommand> commands,
        ScimOperationBudget budget
    )
    {
        var cancellationToken = budget.Token;
        await using var component = context.Services.CreateAsyncScope();
        var services = component.ServiceProvider;
        var binding = context.Get<ScimBulkBinding>() ?? throw ScimResourceOperation.Missing();

        if (services.GetRequiredService<IScimResourceService>() is not IScimBulkCycleStore store)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                null,
                "The resource service cannot commit these resolved references together.");
        }

        var depth = binding.MaximumJsonDepth;
        var access = new ScimProvisioningAccess[commands.Count];
        var creates = new ScimBulkCreate[commands.Count];
        var projections = new ScimResourceProjection[commands.Count];
        for (var i = 0; i < commands.Count; i++)
        {
            try
            {
                var cmd = commands[i].Command;
                var grant = await EnsureAccessAsync(services, context.Caller, binding, cmd, true, cancellationToken)
                    .ConfigureAwait(false);

                access[i] = grant;
                var type = cmd.ResourceType;
                var data = ScimUnknownMemberNotice.Check(
                    services,
                    context.Caller,
                    grant,
                    type,
                    cmd.Method,
                    cmd.CopyDataUtf8(),
                    depth);

                var input = ScimProvisioningFields.ParseInput(
                    data,
                    type,
                    depth,
                    grant,
                    cmd.Method == ScimHttpMethods.Post);

                var supplied = ScimProvisioningFields.CheckInput(grant, type, input);
                var projection = binding.Release?.Bind(cmd, grant, supplied)
                    ?? ScimBulkResponseRelease.Project(type, grant, supplied);

                projections[i] = projection;
                var scope = type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id
                    ? grant.Scope.WithEnrollmentResponse(path => (context.Services.GetService<ScimBulkOptions>()
                                ?.IncludeSuccessResponses
                            ?? true)
                        && projection.IncludesField(type.BaseSchema.Id, path))
                    : grant.Scope;

                creates[i] = new ScimBulkCreate(
                    commands[i].ReservedId,
                    scope.WithMemberCarriers(binding.MemberCarriersFor(cmd.OriginalIndex)),
                    type,
                    input);
            }
            catch (ScimProtocolException failure)
            {
                throw new ScimBulkCycleException(i, failure);
            }
        }

        var resources = await budget
            .WriteAsync(budgetCancellationToken => store.CreateCycleAsync(creates, budgetCancellationToken))
            .ConfigureAwait(false);

        var outcomes = new ScimBulkOutcome[creates.Length];
        for (var i = 0; i < outcomes.Length; i++)
        {
            using var carriers = await ScimMemberAgreement
                .CarriersAsync(
                    store as IScimMemberCarrierStore,
                    access[i],
                    creates[i].Type,
                    resources[i],
                    cancellationToken)
                .ConfigureAwait(false);

            var selected = ScimProvisioningSelection.Project(
                resources[i],
                creates[i].Type,
                access[i],
                projections[i],
                "application/scim+json",
                creates[i].ReservedId,
                ScimMemberView.Response(carriers));

            outcomes[i] = new ScimBulkOutcome(
                ScimHttpStatusCodes.Created,
                selected.Location,
                creates[i].ReservedId,
                selected.EntityTag,
                JsonSerializer.SerializeToElement(selected.Document));
        }

        return outcomes;
    }
}
