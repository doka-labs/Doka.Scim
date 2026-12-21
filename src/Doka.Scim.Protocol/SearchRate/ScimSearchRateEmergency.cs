namespace Doka.Scim.Protocol.Search;

/// <summary>Finite host-qualified instance substitute and recovery proof for an actual shared-store outage.</summary>
[PublicAPI]
public sealed record ScimSearchRateEmergency(
    string Contract,
    ScimSearchRateBudget Client,
    ScimSearchRateBudget Aggregate,
    DateTimeOffset ExpiresAt,
    Func<IServiceProvider, IScimSearchRateStorage> Storage,
    Func<ScimOperationContext, CancellationToken, Task<bool>> MayReturnToShared
)
{
    internal void Validate(
        ScimSearchRateOptions options
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Contract);
        ArgumentNullException.ThrowIfNull(Storage);
        ArgumentNullException.ThrowIfNull(MayReturnToShared);
        Client.Validate();
        Aggregate.Validate();
        if (options.InstanceBudgets
            || (options.Acquisition != ScimSearchRateAcquisition.InstallationOnly
                && Client.Capacity < options.MaximumWeight)
            || (options.Acquisition != ScimSearchRateAcquisition.ClientOnly
                && Aggregate.Capacity < options.MaximumWeight)
            || Client.Capacity > options.Client.Capacity
            || Aggregate.Capacity > options.Aggregate.Capacity
            || (decimal)Client.Replenishment / Client.Period.Ticks
            > (decimal)options.Client.Replenishment / options.Client.Period.Ticks
            || (decimal)Aggregate.Replenishment / Aggregate.Period.Ticks
            > (decimal)options.Aggregate.Replenishment / options.Aggregate.Period.Ticks)
        {
            throw new InvalidOperationException("The emergency scope requires bounded substitute budgets.");
        }
    }
}
