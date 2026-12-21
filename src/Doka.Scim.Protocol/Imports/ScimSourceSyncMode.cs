namespace Doka.Scim.Protocol.Importing;

/// <summary>Selects how a source sync treats the resources of its source that a file does not list.</summary>
[PublicAPI]
public enum ScimSourceSyncMode
{
    /// <summary>The file is the complete state of the source; unlisted resources are removed.</summary>
    Complete,

    /// <summary>The file lists only changed resources; unlisted resources stay as they are.</summary>
    Changes,
}
