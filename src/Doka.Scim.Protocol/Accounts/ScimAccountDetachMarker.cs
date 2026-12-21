namespace Doka.Scim.Protocol.Accounts;

/// <summary>Optional local lifecycle signal after an explicit detach.</summary>
[PublicAPI]
public enum ScimAccountDetachMarker
{
    /// <summary>Keep existing local markers.</summary>
    Preserve,

    /// <summary>Signal any explicit detach.</summary>
    OnDetach,

    /// <summary>Signal detach only when the account loses its final participating source.</summary>
    OnFinalDetach,
}
