namespace Doka.Scim.Protocol.Async;

/// <summary>A registered RFC 8935 delivery failure without diagnostic key or token material.</summary>
[PublicAPI]
public sealed class ScimSetValidationException : ScimProtocolException
{
    internal ScimSetValidationException(
        string errorCode
    ) : base(ScimHttpStatusCodes.BadRequest, null, "The security event could not be accepted.")
    {
        ErrorCode = errorCode;
    }

    /// <summary>Gets the case-sensitive SET delivery error for push or poll acknowledgments.</summary>
    public string ErrorCode { get; }
}
