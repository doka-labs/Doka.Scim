namespace Doka.Scim.Protocol.Patch;

/// <summary>Identifies the mutation to apply in request order.</summary>
[PublicAPI]
public enum ScimPatchAction
{
    /// <summary>Add the supplied values according to the target schema.</summary>
    Add,

    /// <summary>Replace the selected values.</summary>
    Replace,

    /// <summary>Remove values selected by the SCIM path.</summary>
    Remove,

    /// <summary>Remove only the explicitly identified group memberships.</summary>
    RemoveMembersById,
}
