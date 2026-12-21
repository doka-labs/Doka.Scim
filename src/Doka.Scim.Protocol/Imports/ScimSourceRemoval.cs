namespace Doka.Scim.Protocol.Importing;

/// <summary>Selects what a complete source sync does with a resource the file no longer lists.</summary>
[PublicAPI]
public enum ScimSourceRemoval
{
    /// <summary>Sets <c>active</c> to false on a User and deletes a Group, which has no active state.</summary>
    Deactivate,

    /// <summary>Deletes the User or Group.</summary>
    Delete,
}
