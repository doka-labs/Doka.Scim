namespace Doka.Scim.Protocol.Discovery;

/// <summary>The transport-free result of one discovery read, for the channel to answer with.</summary>
internal sealed record ScimDiscoveryOutcome
{
    /// <summary>Gets the shape of the answer.</summary>
    internal required ScimDiscoveryAnswer Answer { get; init; }

    /// <summary>Gets the methods the endpoint allows, for a method answer.</summary>
    internal string? Allow { get; init; }

    /// <summary>Gets the location of the read document, or null when the document reports none.</summary>
    internal string? ContentLocation { get; init; }

    /// <summary>Gets the selected document, for a document answer.</summary>
    internal JsonObject? Document { get; init; }

    /// <summary>Gets the view the document was built from, for a document answer.</summary>
    internal ScimDiscoveryAccess? Access { get; init; }
}
