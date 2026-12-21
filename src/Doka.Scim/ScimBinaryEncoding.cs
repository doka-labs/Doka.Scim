namespace Doka.Scim;

/// <summary>The RFC 4648 wire alphabet declared by a SCIM binary attribute.</summary>
[PublicAPI]
public enum ScimBinaryEncoding
{
    /// <summary>The standard alphabet in section 4.</summary>
    Base64,

    /// <summary>The URL- and filename-safe alphabet in section 5.</summary>
    Base64Url,
}
