namespace Doka.Scim.Protocol;

/// <summary>Reports a protocol failure with a client-safe explanation.</summary>
[PublicAPI]
public class ScimProtocolException : Exception
{
    /// <summary>Creates a protocol error using an HTTP status and an optional SCIM error keyword.</summary>
    /// <param name="status">HTTP error status.</param>
    /// <param name="scimType">SCIM error keyword when the protocol supplies one.</param>
    /// <param name="detail">
    ///     Public diagnostic text suitable for the response. Exclude request values and credentials.
    /// </param>
    public ScimProtocolException(
        int status,
        string? scimType,
        string detail
    ) : base(detail)
    {
        ArgumentNullException.ThrowIfNull(detail);
        ArgumentOutOfRangeException.ThrowIfLessThan(status, ScimHttpStatusCodes.BadRequest);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(status, 599);
        Status = status;
        ScimType = scimType;
    }

    /// <summary>Gets the HTTP response status.</summary>
    public int Status { get; }

    /// <summary>Gets the SCIM error keyword when one applies.</summary>
    public string? ScimType { get; }

    /// <summary>Gets or sets the location that the error answer of a subject alias operation reports.</summary>
    /// <remarks>
    ///     WHY: An operation without a transport cannot set a response header, so the location travels with the
    ///     error to the channel that answers it.
    /// </remarks>
    internal string? Location { get; set; }

    /// <summary>Gets or sets whether the operation checked the subject's resource and withheld its location.</summary>
    internal bool LocationWithheld { get; set; }

    /// <summary>
    ///     Gets whether the error reports a failure of the provider, such as an unreachable store or an expired
    ///     operation budget, and not the request or a missing capability.
    /// </summary>
    internal bool IsProviderFailure => Status is >= ScimHttpStatusCodes.InternalServerError
        and not ScimHttpStatusCodes.NotImplemented;

    /// <summary>Gets the reason of a refused admission, or null when the error has another cause.</summary>
    internal ScimAdmissionRefusal? AdmissionRefusal { get; init; }
}
