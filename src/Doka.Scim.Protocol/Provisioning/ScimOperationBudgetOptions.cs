namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Separate post-reception processing limits for authoritative reads and synchronous write attempts.</summary>
[PublicAPI]
public sealed class ScimOperationBudgetOptions
{
    /// <summary>Maximum time to produce the complete authorized read or search result.</summary>
    public TimeSpan Read { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Maximum time for a write attempt including its atomic mappings.</summary>
    public TimeSpan Write { get; init; } = TimeSpan.FromSeconds(30);
}
