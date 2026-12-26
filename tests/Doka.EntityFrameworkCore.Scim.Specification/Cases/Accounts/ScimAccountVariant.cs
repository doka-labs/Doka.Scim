namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>The way an account projection reaches the accounts of the application.</summary>
public enum ScimAccountVariant
{
    /// <summary>The accounts live in the context of the SCIM store.</summary>
    SameContext,

    /// <summary>A second context joins the transaction of the SCIM store.</summary>
    SharedTransaction,

    /// <summary>The outbox delivers the effects to a separate recipient.</summary>
    Durable,
}
