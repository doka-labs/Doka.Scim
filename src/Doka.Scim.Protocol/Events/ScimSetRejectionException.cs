namespace Doka.Scim.Protocol.Events;

/// <summary>A SET recipient rejected a push with a recognized RFC 8935 error category.</summary>
[PublicAPI]
public sealed class ScimSetRejectionException : HttpRequestException
{
    internal ScimSetRejectionException(
        string errorCode
    ) : base("The peer rejected the SET.", null, HttpStatusCode.BadRequest)
    {
        ErrorCode = errorCode;
    }

    /// <summary>Gets the case-sensitive registered category without the recipient's free-form description.</summary>
    public string ErrorCode { get; }
}
