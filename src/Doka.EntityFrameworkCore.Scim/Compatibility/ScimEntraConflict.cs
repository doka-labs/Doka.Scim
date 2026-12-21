namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Identifies which documented Entra inventory rule would be violated.</summary>
[PublicAPI]
public enum ScimEntraConflict
{
    /// <summary>Two groups in the scoped inventory have equivalent display names.</summary>
    GroupDisplayName,

    /// <summary>One user's submitted email list assigns multiple work addresses.</summary>
    UserWorkEmails,
}
