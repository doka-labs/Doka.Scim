namespace Doka.Scim.Protocol.Rest;

/// <summary>
///     What the store keeps of an answered request: its status, the resource it changed and the code of its problem.
/// </summary>
/// <remarks>
///     A receipt holds no record and no quoted input, so it carries no personal data of the record. A retry reads the
///     current representation of the resource instead.
/// </remarks>
[PublicAPI]
public sealed record ScimIdempotencyReceipt
{
    /// <summary>Describes the answer to a request.</summary>
    /// <param name="status">The status of the answer.</param>
    /// <param name="resourceId">The SCIM id of the resource, or null when the request changed none.</param>
    /// <param name="problemCode">One of <see cref="ScimRestProblemCodes" />, or null.</param>
    public ScimIdempotencyReceipt(
        int status,
        string? resourceId,
        string? problemCode
    )
    {
        Status = status;
        ResourceId = resourceId;
        ProblemCode = problemCode;
    }

    /// <summary>Gets the status of the answer.</summary>
    public int Status { get; }

    /// <summary>Gets the SCIM id of the resource, or null when the request changed none.</summary>
    public string? ResourceId { get; }

    /// <summary>Gets the code of the problem, or null.</summary>
    public string? ProblemCode { get; }
}
