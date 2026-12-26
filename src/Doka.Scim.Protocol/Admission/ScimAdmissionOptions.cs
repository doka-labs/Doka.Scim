namespace Doka.Scim.Protocol.Admission;

/// <summary>Controls active SCIM work and the optional bounded wait for capacity.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimAdmissionOptions
{
    /// <summary>Maximum number of occupied permits in the selected coordination scope.</summary>
    public int Capacity { get; init; } = 32;

    /// <summary>Enables bounded waiting when capacity is occupied.</summary>
    public bool AllowWaiting { get; init; }

    /// <summary>Maximum waiting callers. The default equals the active capacity.</summary>
    public int? QueueCapacity { get; init; }

    /// <summary>Gets the queue limit in force: the explicit one, otherwise the active capacity.</summary>
    [JsonIgnore]
    internal int EffectiveQueueCapacity => QueueCapacity ?? Capacity;

    /// <summary>Maximum waiting time before a controlled overload response.</summary>
    public TimeSpan MaximumWait { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     Selects the most recent waiter when capacity becomes available. A full queue rejects the newcomer.
    /// </summary>
    public bool NewestFirst { get; init; }
}
