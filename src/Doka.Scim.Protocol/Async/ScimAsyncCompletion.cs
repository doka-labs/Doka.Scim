namespace Doka.Scim.Protocol.Async;

/// <summary>The answer to an accepted single-resource write that completed within the wait budget.</summary>
/// <param name="Result">The released result of the write.</param>
/// <param name="Location">The location to report, or null when the answer reports none.</param>
/// <param name="PatchNoContentTag">The entity tag of a PATCH that answers without content, or null.</param>
/// <param name="Representation">
///     The committed representation to return, or null to return the plain result body.
/// </param>
internal sealed record ScimAsyncCompletion(
    ScimAsyncResult Result,
    string? Location,
    string? PatchNoContentTag,
    ScimSelectedRepresentation? Representation
);
