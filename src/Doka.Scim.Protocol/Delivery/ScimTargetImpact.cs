namespace Doka.Scim.Protocol.Delivery;

/// <summary>Trusted mapping classification of a managed effect that can affect access.</summary>
[PublicAPI]
public enum ScimTargetImpact
{
    /// <summary>No access-sensitive obligation was declared.</summary>
    Ordinary,

    /// <summary>Deactivation of the mapped local account.</summary>
    Deactivate,

    /// <summary>Removal of a right or membership owned by this mapping.</summary>
    Revoke,

    /// <summary>Removal or retirement of a managed target.</summary>
    Retire,
}
