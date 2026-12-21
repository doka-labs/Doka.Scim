namespace Doka.Scim;

/// <summary>The reference types of RFC 7643 section 7 that are not resource type names.</summary>
[PublicAPI]
public static class ScimReferenceTypes
{
    /// <summary>A URI that is not a resource of the service provider.</summary>
    public const string Uri = "uri";

    /// <summary>A resource outside the service provider.</summary>
    public const string External = "external";
}
