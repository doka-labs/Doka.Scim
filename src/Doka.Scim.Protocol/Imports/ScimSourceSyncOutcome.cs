namespace Doka.Scim.Protocol.Importing;

/// <summary>
///     Outcome of one record, or of one removed or cleared resource, of a file channel run, with no field values.
/// </summary>
[PublicAPI]
public enum ScimSourceSyncOutcome
{
    /// <summary>The row created a resource.</summary>
    Created,

    /// <summary>The row replaced the resource with a new revision.</summary>
    Updated,

    /// <summary>The row matched the stored resource; nothing was written.</summary>
    Unchanged,

    /// <summary>The resource was missing from a complete file and was set inactive.</summary>
    Deactivated,

    /// <summary>The resource was missing from a complete file and was deleted.</summary>
    Deleted,

    /// <summary>The row is not an object, or a field failed its mapping or the resource validation.</summary>
    InvalidRow,

    /// <summary>The row has no key.</summary>
    MissingKey,

    /// <summary>Another row of the file has the same key; none of them was written.</summary>
    DuplicateKey,

    /// <summary>More than one resource has the key; none of them was written.</summary>
    AmbiguousTarget,

    /// <summary>A member key of the Group record matches no User or Group.</summary>
    MissingMember,

    /// <summary>The channel may not write the field or the resource, or a higher rank holds the field.</summary>
    Denied,

    /// <summary>The write conflicted with another identity or a concurrent write; a later run retries it.</summary>
    Conflict,

    /// <summary>
    ///     No resource has the key and the channel may not create one, or the resource no longer exists.
    /// </summary>
    MissingTarget,

    /// <summary>
    ///     The complete run of an extra source cleared the fields it wrote on a resource it no longer lists.
    /// </summary>
    Cleared,

    /// <summary>
    ///     The reader could not read the record; <see cref="ScimSourceSyncResult.ErrorCode" /> names the reason.
    /// </summary>
    Unreadable,
}
