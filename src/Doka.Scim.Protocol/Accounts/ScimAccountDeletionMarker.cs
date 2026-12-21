namespace Doka.Scim.Protocol.Accounts;

/// <summary>Optional local lifecycle signal after a source deletion.</summary>
[PublicAPI]
public enum ScimAccountDeletionMarker
{
    /// <summary>Keep current local lifecycle markers.</summary>
    Preserve,

    /// <summary>Signal any deletion of a linked source.</summary>
    OnSourceDeletion,

    /// <summary>Signal deletion only when the account loses its final participating source.</summary>
    OnFinalDeletion,
}
