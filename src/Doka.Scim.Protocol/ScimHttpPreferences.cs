namespace Doka.Scim.Protocol;

/// <summary>The HTTP preferences of RFC 7240 that SCIM requests use.</summary>
[PublicAPI]
public static class ScimHttpPreferences
{
    /// <summary>The client prefers an asynchronous response.</summary>
    public const string RespondAsync = "respond-async";

    /// <summary>How long the client is willing to wait for a synchronous response.</summary>
    public const string Wait = "wait";
}
