namespace Doka.Scim.Protocol.Search;

/// <summary>Trusted host configuration for temporal search budgets, independent from active work limits.</summary>
[PublicAPI]
public sealed record ScimSearchRateOptions
{
    /// <summary>Shared logical installation identity within the same migrated coordination store.</summary>
    public string Installation { get; init; } = "default";

    /// <summary>
    ///     Monotonic configuration generation shared by all hosts of this installation. Increase it when changing
    ///     temporal policy.
    /// </summary>
    public long PolicyRevision { get; init; } = 1;

    /// <summary>
    ///     Durable, unique host identity for explicitly independent instance budgets or waiting positions.
    /// </summary>
    public string? Instance { get; init; }

    /// <summary>Use independent budgets per configured instance, surviving restarts under the same identity.</summary>
    public bool InstanceBudgets { get; init; }

    /// <summary>Limit and order waiting positions per instance even when the budgets themselves are shared.</summary>
    public bool InstanceQueue { get; init; }

    /// <summary>Controls independent or combined budgets and acquisition order.</summary>
    public ScimSearchRateAcquisition Acquisition { get; init; }

    /// <summary>Scoped client quota, shared across channels, page directions and resource types.</summary>
    public ScimSearchRateBudget Client { get; init; } = new(10, 5, TimeSpan.FromSeconds(1));

    /// <summary>Aggregate quota for the logical installation.</summary>
    public ScimSearchRateBudget Aggregate { get; init; } = new(100, 50, TimeSpan.FromSeconds(1));

    /// <summary>Enable a bounded queue on proven rate exhaustion.</summary>
    public bool AllowWaiting { get; init; }

    /// <summary>Maximum live waiting requests in this queue domain.</summary>
    public int QueueCapacity { get; init; } = 50;

    /// <summary>Maximum time after the first actual queue entry.</summary>
    public TimeSpan MaximumWait { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Prefer the most recently queued eligible position instead of the oldest.</summary>
    public bool NewestFirst { get; init; }

    /// <summary>Largest validated request cost emitted by the selected weight policy.</summary>
    public int MaximumWeight { get; init; } = 1;

    /// <summary>Computes a positive known cost before protected work. Defaults to one.</summary>
    public Func<ScimOperationContext, ScimProvisioningScope, int>? Weight { get; init; }

    /// <summary>
    ///     Explicit external host or gateway policy. True attests prior trusted admission under the installation
    ///     contract.
    /// </summary>
    public Func<ScimOperationContext, ScimProvisioningScope, CancellationToken, Task<bool>>? GatewayAdmission
    {
        get;
        init;
    }

    /// <summary>Qualified failover for a proven coordination outage with known non-acquisition.</summary>
    public ScimSearchRateEmergency? Emergency { get; init; }

    /// <summary>Authorizes correction of a proven provider failure before execution. False retains the debit.</summary>
    public Func<ScimProvisioningScope, Exception, bool>? CorrectBeforeExecution { get; init; }

    /// <summary>Explicit User.password comparison grant for the authenticated actor, tenant and source.</summary>
    public Func<ScimProvisioningScope, bool>? CanComparePassword { get; init; }

    /// <summary>Scoped password candidate budget, independent of the general client budget.</summary>
    public ScimSearchRateBudget CandidateClient { get; init; } = new(100, 10, TimeSpan.FromMinutes(1));

    /// <summary>Shared password candidate budget for the logical installation.</summary>
    public ScimSearchRateBudget CandidateAggregate { get; init; } = new(100, 100, TimeSpan.FromMinutes(1));

    /// <summary>Controls acquisition across general searches and password candidates.</summary>
    public ScimPasswordBudgetOrder CandidateOrder { get; init; }

    internal bool SupportsGatewayCandidates => CandidateOrder == ScimPasswordBudgetOrder.SearchFirst;

    internal void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Installation);
        if (PolicyRevision <= 0
            || !Enum.IsDefined(Acquisition)
            || ((InstanceBudgets || InstanceQueue || Emergency is not null) && string.IsNullOrWhiteSpace(Instance))
            || QueueCapacity <= 0
            || MaximumWait <= TimeSpan.Zero
            || MaximumWait > TimeSpan.FromMilliseconds(uint.MaxValue - 1))
        {
            throw new InvalidOperationException("Invalid temporal search rate policy.");
        }

        if (MaximumWeight <= 0
            || (Weight is null && MaximumWeight != 1)
            || (Acquisition != ScimSearchRateAcquisition.InstallationOnly && MaximumWeight > Client.Capacity)
            || (Acquisition != ScimSearchRateAcquisition.ClientOnly && MaximumWeight > Aggregate.Capacity))
        {
            throw new InvalidOperationException("The selected search weights must fit each required budget.");
        }

        CandidateClient.Validate();
        CandidateAggregate.Validate();
        if (!Enum.IsDefined(CandidateOrder))
        {
            throw new InvalidOperationException("Unknown password budget order.");
        }

        Client.Validate();
        Aggregate.Validate();
        Emergency?.Validate(this);
    }
}
