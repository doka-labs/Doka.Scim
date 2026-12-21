namespace Doka.Scim.Protocol.Importing;

/// <summary>Identifies the resource kind of a source sync result.</summary>
[PublicAPI]
public enum ScimSourceSyncKind
{
    /// <summary>A User of the source.</summary>
    User,

    /// <summary>A Group of the source.</summary>
    Group,
}
