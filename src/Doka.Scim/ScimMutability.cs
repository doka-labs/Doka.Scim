namespace Doka.Scim;

/// <summary>Defines when an attribute can be assigned.</summary>
[PublicAPI]
public enum ScimMutability
{
    /// <summary>May be read and written.</summary>
    ReadWrite,

    /// <summary>Assigned by the provider.</summary>
    ReadOnly,

    /// <summary>May be assigned once.</summary>
    Immutable,

    /// <summary>May be assigned but its value cannot be returned.</summary>
    WriteOnly,
}
