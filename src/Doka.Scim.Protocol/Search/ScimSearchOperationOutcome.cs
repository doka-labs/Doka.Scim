namespace Doka.Scim.Protocol.Search;

/// <summary>The transport-free result of one search, for the channel to answer with.</summary>
internal sealed record ScimSearchOperationOutcome
{
    /// <summary>Gets the shape of the answer.</summary>
    internal required ScimSearchOperationAnswer Answer { get; init; }

    /// <summary>Gets the serialized list response, for a page answer.</summary>
    internal byte[]? Body { get; init; }
}
