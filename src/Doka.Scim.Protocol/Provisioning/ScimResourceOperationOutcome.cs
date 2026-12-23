namespace Doka.Scim.Protocol.Provisioning;

/// <summary>The transport-free result of one operation on a single resource, for the channel to answer with.</summary>
internal sealed record ScimResourceOperationOutcome
{
    /// <summary>Gets the shape of the answer.</summary>
    internal required ScimResourceOperationAnswer Answer { get; init; }

    /// <summary>Gets the response status.</summary>
    internal int Status { get; init; }

    /// <summary>Gets the location to report, or null when the answer reports none.</summary>
    /// <remarks>A redirect reports the bound resource; the channel appends the original query.</remarks>
    internal string? Location { get; init; }

    /// <summary>Gets the location of the returned representation.</summary>
    internal string? ContentLocation { get; init; }

    /// <summary>Gets the selected representation, or null when the answer has no body.</summary>
    internal ScimSelectedRepresentation? Representation { get; init; }

    /// <summary>Gets the private cache policy a read may answer with.</summary>
    internal ScimPrivateResponseCache? Cache { get; init; }

    /// <summary>Gets the last modification of the representation a read or a write reports.</summary>
    internal DateTimeOffset? LastModified { get; init; }

    /// <summary>
    ///     Gets the fields the caller may read, by schema and attribute path, for an answer that reads or writes.
    /// </summary>
    internal Func<string, string, bool>? CanReadField { get; init; }

    /// <summary>Gets the committed result of a write.</summary>
    internal ScimResourceOperation.WriteResult? Write { get; init; }

    /// <summary>Gets whether a PATCH answers without content, with only its location and entity tag.</summary>
    internal bool PatchNoContent { get; init; }

    /// <summary>Gets the accepted state, for an accepted answer.</summary>
    internal ScimAsyncAccepted? Accepted { get; init; }

    /// <summary>Gets the result that completed within the wait budget, for a completed answer.</summary>
    internal ScimAsyncCompletion? Completed { get; init; }
}
