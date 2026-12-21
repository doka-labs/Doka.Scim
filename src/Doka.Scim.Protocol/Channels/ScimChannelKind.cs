namespace Doka.Scim.Protocol.Channels;

/// <summary>Transport through which a configured channel reaches the tenant inventory.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public enum ScimChannelKind
{
    /// <summary>A SCIM client using the protocol endpoints.</summary>
    Scim,

    /// <summary>A REST client using the customer format of its mapping.</summary>
    Rest,

    /// <summary>A CSV or JSON file delivered by the customer.</summary>
    File,
}
