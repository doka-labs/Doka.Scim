namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Disposition of existing Device references when their EndpointApp is deleted.</summary>
[PublicAPI]
public enum ScimEnterpriseReferenceDisposition
{
    /// <summary>Preserve the SCIM Device representation; the deleted EndpointApp no longer conveys authority.</summary>
    Preserve,

    /// <summary>Reject this deletion while a scoped reference to this exact resource still exists.</summary>
    Restrict,

    /// <summary>Remove references by authorized, fully validated Device writes in the same commit.</summary>
    Clean,
}
