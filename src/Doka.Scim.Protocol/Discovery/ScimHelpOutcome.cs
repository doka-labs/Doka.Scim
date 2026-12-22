namespace Doka.Scim.Protocol.Discovery;

/// <summary>The transport-free result of one read of the help page, for the channel to answer with.</summary>
internal sealed record ScimHelpOutcome
{
    /// <summary>Gets the shape of the answer.</summary>
    internal required ScimDiscoveryAnswer Answer { get; init; }

    /// <summary>Gets the methods the page allows, for a method answer.</summary>
    internal string? Allow { get; init; }

    /// <summary>Gets the HTML document, for a document answer.</summary>
    internal string? Page { get; init; }
}
