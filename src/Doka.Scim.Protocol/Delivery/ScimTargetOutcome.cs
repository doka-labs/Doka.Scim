namespace Doka.Scim.Protocol.Delivery;

/// <summary>Verified classification of one external target attempt.</summary>
[PublicAPI]
public enum ScimTargetOutcome
{
    /// <summary>The adapter cannot establish whether the effect occurred.</summary>
    Unknown,

    /// <summary>The target durably confirmed the intended business effect.</summary>
    Confirmed,

    /// <summary>The adapter proved that retrying after a delay is appropriate.</summary>
    Transient,

    /// <summary>A permanent failure requires correction or recovery.</summary>
    Permanent,
}
