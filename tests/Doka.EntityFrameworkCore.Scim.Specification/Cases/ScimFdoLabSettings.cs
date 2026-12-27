using Doka.Scim.Protocol.Credentials;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Host settings of one FDO delivery case.</summary>
internal sealed record ScimFdoLabSettings
{
    internal ScimFdoLabClock Clock { get; init; } = new();

    internal ScimFdoLabKeyRing Keys { get; } = new();

    /// <summary>Gets a key ring that several hosts share; null uses <see cref="Keys" />.</summary>
    internal IDataProtectionProvider? HostKeys { get; init; }

    /// <summary>Gets the host's own transfer protection; null keeps the shipped one.</summary>
    internal IScimFdoTransferProtection? TransferProtection { get; init; }

    internal QueryTrackingBehavior Tracking { get; init; } = QueryTrackingBehavior.TrackAll;

    internal TimeSpan? Lifetime { get; init; }

    internal TimeSpan? Retention { get; init; }

    /// <summary>Gets the mapping generation of the Device route; the owner accepts only the default.</summary>
    internal long Generation { get; init; } = 2;

    /// <summary>Gets a second collection of the same source with the same owner and mapping; null registers only the
    /// Device collection.</summary>
    internal ScimFdoLabCollection? Second { get; init; }

    /// <summary>Gets the action that runs at each authorization of the owner with its number, from one.</summary>
    internal Action<int>? Authorizing { get; init; }

    /// <summary>Gets what the owner does with an import, given its number; null uses the outcome of the
    /// owner.</summary>
    internal Func<int, CancellationToken, Task<ScimFdoOwnerResult?>>? Importing { get; init; }

    /// <summary>Gets whether the owner also repairs its blocked transfers.</summary>
    internal bool OwnerRecovers { get; init; }

    // WHY: The cases advance the clock past the voucher deadline. The attempt budget has to outlast it, or the
    // dispatcher would end the message for its budget before it asks the receiver.
    internal ScimDeliveryOptions Delivery { get; init; } = new()
    {
        Budget = TimeSpan.FromDays(400),
        HistoryRetention = TimeSpan.FromDays(400),
        AutomaticRecovery = false,
    };
}

/// <summary>A further Device collection whose route differs only in its collection and its two durations.</summary>
internal sealed record ScimFdoLabCollection(
    TimeSpan? Lifetime = null,
    TimeSpan? Retention = null
)
{
    internal ScimResourceTypeDefinition Type { get; } = new(
        "Sensor",
        "/Sensors",
        ScimDeviceResourceTypes.Device.BaseSchema,
        ScimDeviceResourceTypes.Device.Extensions);
}

/// <summary>
///     The host clock. It starts at the real time because the key ring checks the system clock, and it only moves
///     forward. A frozen clock moves only when the test advances it.
/// </summary>
internal sealed class ScimFdoLabClock : TimeProvider
{
    private readonly DateTimeOffset? _start;
    private TimeSpan _offset;

    internal ScimFdoLabClock(
        bool frozen = false
    )
    {
        _start = frozen
            ? DateTimeOffset.UtcNow
            : null;
    }

    public override DateTimeOffset GetUtcNow() => (_start ?? base.GetUtcNow()) + _offset;

    internal void Advance(
        TimeSpan step
    ) => _offset += step;
}
