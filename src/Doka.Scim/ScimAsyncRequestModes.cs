namespace Doka.Scim;

/// <summary>The asynchronous request support values of RFC 9967.</summary>
[PublicAPI]
public static class ScimAsyncRequestModes
{
    /// <summary>Asynchronous requests are not supported.</summary>
    public const string None = "none";

    /// <summary>Long-running requests are processed asynchronously.</summary>
    [SuppressMessage(
        "Naming",
        "CA1720:Identifier contains type name",
        Justification = "The name spells the asyncRequest value of RFC 9967.")]
    public const string Long = "long";

    /// <summary>Requests are processed asynchronously when the client asks for it.</summary>
    public const string Request = "request";
}
