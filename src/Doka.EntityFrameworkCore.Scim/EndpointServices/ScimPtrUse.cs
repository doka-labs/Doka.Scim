namespace Doka.EntityFrameworkCore.Scim;

/// <summary>How the receiver used a reverse lookup for this single authorization probe.</summary>
[PublicAPI]
public enum ScimPtrUse
{
    /// <summary>Missing, unrelated or insufficiently qualified provenance or timing.</summary>
    Unqualified,

    /// <summary>No acceptable positive match under the current policy.</summary>
    Denied,

    /// <summary>A qualified, unexpired positive record.</summary>
    Fresh,

    /// <summary>A zero-TTL positive answer for the current probe.</summary>
    CurrentProbeOnly,

    /// <summary>Explicit use of a bounded stale record after a temporary failure.</summary>
    ServeStale,
}
