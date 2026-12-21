namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Explicit audit permissions independent of ordinary SCIM reads and writes.</summary>
[PublicAPI]
public enum ScimJournalAction
{
    /// <summary>Read resource history metadata in the specified inventory.</summary>
    ReadHistory,

    /// <summary>Read status or change the scoped retention period.</summary>
    ManageRetention,

    /// <summary>Erase history for an explicitly selected resource.</summary>
    EraseResourceHistory,
}
