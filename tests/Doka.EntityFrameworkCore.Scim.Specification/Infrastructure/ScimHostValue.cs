namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>A row of the host application that a resource mapping stages for every created resource.</summary>
internal sealed class ScimHostValue
{
    public int Id { get; init; }

    public string ResourceId { get; init; } = "";

    /// <summary>Maps the host rows to their table.</summary>
    internal static void ConfigureModel(
        ModelBuilder builder
    ) => builder
        .Entity<ScimHostValue>()
        .ToTable("AllocationHostValues");
}

/// <summary>Stages one host row with the id of every resource a write produces.</summary>
internal sealed class ScimHostValueMapping<T> : IScimResourceMapping<T>
    where T : DbContext
{
    public Task StageAsync(
        T context,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceSnapshot? before,
        ScimResourceSnapshot? after,
        CancellationToken cancellationToken
    )
    {
        var written = after ?? throw new InvalidOperationException("The mapping received no written resource.");
        context.Add(
            new ScimHostValue
            {
                ResourceId = written
                        .Resource
                        .GetProperty("id")
                        .GetString()
                    ?? throw new InvalidOperationException("The written resource has no id."),
            });

        return Task.CompletedTask;
    }
}

/// <summary>
/// A target receiver that confirms endpoint applications of the integration tenant and records their ids.
/// </summary>
internal sealed class ScimIdReceiver : IScimTargetReceiver
{
    internal List<string> Ids { get; } = [];

    public bool CanRepeatUnknown => true;

    public Task<bool> IsAuthorizedAsync(
        ScimTargetOperation operation,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    ) => Task.FromResult(operation is { Tenant: "id-integration", ResourceType: "EndpointApp" });

    public Task<ScimTargetResult> DeliverAsync(
        ScimTargetOperation operation,
        JsonElement values,
        CancellationToken cancellationToken
    )
    {
        Ids.Add(operation.ResourceId);

        return Task.FromResult(new ScimTargetResult(ScimTargetOutcome.Confirmed));
    }
}
