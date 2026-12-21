namespace Doka.Scim.Protocol.Async;

/// <summary>The payload member names of the SCIM provisioning events of RFC 9967.</summary>
[PublicAPI]
public static class ScimEventMembers
{
    /// <summary>The full representation or PATCH operations a provisioning event carries.</summary>
    public const string Data = "data";

    /// <summary>The attributes a provisioning notice names.</summary>
    public const string Attributes = "attributes";

    /// <summary>The resource version a provisioning event reports.</summary>
    public const string Version = "version";
}
