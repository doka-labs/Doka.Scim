namespace Doka.Scim.ReferenceHost;

/// <summary>Words the write conflicts of an active Entra binding for clients and grants no administration.</summary>
/// <remarks>
///     WHY: The provider answers a write that breaks a rule of the binding with the error of that rule only when the
///     host registers an authority; without one the client gets a 503 and repeats the write. The administrative
///     commands bring their own authority, so a request never gets one of these grants.
/// </remarks>
internal sealed class ReferenceEntraConflicts : IScimEntraProfileAuthority
{
    public bool CanManage(
        ScimProvisioningScope administrator,
        string connectionId
    ) => false;

    public bool CanInspect(
        ScimProvisioningScope administrator,
        ScimEntraConflict rule,
        string resourceId
    ) => false;

    public string DescribeWriteConflict(
        ScimEntraConflict rule
    ) => rule switch
    {
        ScimEntraConflict.GroupDisplayName => "Another group already uses this display name.",
        ScimEntraConflict.UserWorkEmails => "A user can have only one email address of the type work.",
        _ => "The resource conflicts with a rule of the Entra profile.",
    };
}
