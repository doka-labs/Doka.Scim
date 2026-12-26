namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Names the registration through which the account effects of a case reach the application.</summary>
public enum ScimAccountPath
{
    /// <summary>The host writes the account in the context of the SCIM store.</summary>
    SameContext,

    /// <summary>The host writes the account in a context of its own on the connection of the store.</summary>
    SharedConnection,

    /// <summary>A worker delivers the committed effects to the database of a recipient.</summary>
    Durable,
}
