namespace Doka.Scim.Protocol.Rest;

/// <summary>The transport-free answer to one REST request.</summary>
internal sealed record ScimRestOutcome
{
    private const string RecordMediaType = "application/json";
    private const string ProblemMediaType = "application/problem+json";

    /// <summary>Gets the response status.</summary>
    internal required int Status { get; init; }

    /// <summary>Gets the serialized body, or null when the answer has none.</summary>
    internal byte[]? Body { get; init; }

    /// <summary>Gets the entity tag of the customer record the answer carries, or null.</summary>
    internal string? EntityTag { get; init; }

    /// <summary>Gets the modification time of the customer record the answer carries, or null.</summary>
    internal DateTimeOffset? LastModified { get; init; }

    /// <summary>Gets the Date the answer sends, or null when the transport dates it.</summary>
    internal DateTimeOffset? Date { get; init; }

    /// <summary>Gets the methods the answer lists in Allow, or an empty list when it sends no Allow.</summary>
    internal ImmutableArray<string> Allow { get; init; } = [];

    /// <summary>Gets whether the body is a problem detail.</summary>
    internal bool IsProblem { get; init; }

    /// <summary>Gets the code of the problem, or null when the problem says no more than its status.</summary>
    internal string? ProblemCode { get; init; }

    /// <summary>Gets the SCIM id of the record the answer carries, or null.</summary>
    internal string? ResourceId { get; init; }

    /// <summary>Gets whether the request created the addressed record, whose location is the request target.</summary>
    internal bool Created => Status == ScimHttpStatusCodes.Created;

    /// <summary>Gets the media type of the body.</summary>
    internal string ContentType => IsProblem
        ? ProblemMediaType
        : RecordMediaType;

    /// <inheritdoc />
    public override string ToString() => nameof(ScimRestOutcome);
}
