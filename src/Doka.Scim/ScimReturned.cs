namespace Doka.Scim;

/// <summary>Defines when a value is included in a response.</summary>
[PublicAPI]
public enum ScimReturned
{
    /// <summary>Returned by default.</summary>
    Default,

    /// <summary>Always returned when present and authorized.</summary>
    Always,

    /// <summary>Never returned.</summary>
    Never,

    /// <summary>Returned when explicitly requested or supplied under the operation-specific rules.</summary>
    Request,
}
