namespace Doka.Scim;

/// <summary>The values of the mutability characteristic of RFC 7643 section 7.</summary>
[PublicAPI]
public static class ScimMutabilityValues
{
    /// <summary>The attribute cannot be changed.</summary>
    public const string ReadOnly = "readOnly";

    /// <summary>The attribute can be changed.</summary>
    public const string ReadWrite = "readWrite";

    /// <summary>The attribute can be set once and not changed after.</summary>
    public const string Immutable = "immutable";

    /// <summary>The attribute can be changed but is never returned.</summary>
    public const string WriteOnly = "writeOnly";
}
