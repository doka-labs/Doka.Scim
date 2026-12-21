namespace Doka.Scim.Protocol.Async;

/// <summary>The members and the SCIM format of the subject identifiers of RFC 9493 and RFC 9967.</summary>
[PublicAPI]
public static class ScimSubjectIdentifiers
{
    /// <summary>The member that names the format of a subject identifier.</summary>
    public const string Format = "format";

    /// <summary>The member that carries the resource URI in the SCIM format.</summary>
    public const string Uri = "uri";

    /// <summary>The SCIM format of RFC 9967.</summary>
    public const string ScimFormat = "scim";
}
