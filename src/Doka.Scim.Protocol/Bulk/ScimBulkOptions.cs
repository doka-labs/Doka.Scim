namespace Doka.Scim.Protocol.Bulk;

/// <summary>Operational payload and response policy for a Bulk endpoint.</summary>
[PublicAPI]
public sealed class ScimBulkOptions
{
    internal static ScimBulkOptions Default { get; } = new();

    /// <summary>Maximum declared operations, including operations that would subsequently fail.</summary>
    public int MaxOperations { get; init; } = ScimServiceCapabilities.DefaultBulkMaxOperations;

    /// <summary>Maximum bytes at each content coding stage, including the wire representation.</summary>
    public int MaxPayloadBytes { get; init; } = ScimServiceCapabilities.DefaultBulkMaxPayloadSize;

    /// <summary>Forces serial dispatch even when scope, effect and capacity isolation could be proven.</summary>
    public bool ForceSerial { get; init; }

    /// <summary>Holds one permit for the whole serial request instead of reacquiring per logical operation.</summary>
    public bool ReserveSerialRequest { get; init; }

    /// <summary>
    ///     Includes authorized successful representations in a BulkResponse, including one returned within a requested
    ///     wait.
    /// </summary>
    public bool IncludeSuccessResponses { get; init; } = true;

    internal static (int Operations, int Bytes) EffectiveLimits(
        ScimBulkOptions? host,
        ScimServiceCapabilities? binding
    )
    {
        if (host is null)
        {
            return binding is null
                ? (Default.MaxOperations, Default.MaxPayloadBytes)
                : (binding.BulkMaxOperations, binding.BulkMaxPayloadSize);
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(host.MaxOperations);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(host.MaxPayloadBytes);

        return binding?.BulkLimits(host.MaxOperations, host.MaxPayloadBytes)
            ?? (host.MaxOperations, host.MaxPayloadBytes);
    }
}
