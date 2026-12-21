namespace Doka.Scim;

/// <summary>Declares the uniqueness scope of an attribute.</summary>
[PublicAPI]
public enum ScimUniqueness
{
    /// <summary>Values may be shared by multiple resources.</summary>
    None,

    /// <summary>A value should be unique within the service provider.</summary>
    Server,

    /// <summary>A value should be globally unique.</summary>
    Global,
}
