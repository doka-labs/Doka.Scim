namespace Doka.Scim.Protocol.Discovery;

/// <summary>Decides the answer to an authenticated request for a path below the provider that nothing serves.</summary>
internal static class ScimUnknownPath
{
    /// <summary>The version segment of the only supported protocol version.</summary>
    internal const string CurrentVersion = "v2";

    /// <summary>Returns the error to answer with for the unserved path below the provider's mount.</summary>
    /// <param name="path">The unserved path below the mount, without a leading slash, or null.</param>
    internal static ScimProtocolException Answer(
        string? path
    ) => UnsupportedVersion(path)
        ? new ScimProtocolException(
            ScimHttpStatusCodes.BadRequest,
            ScimErrorKeywords.InvalidVers,
            "The specified SCIM protocol version is not supported.")
        : new ScimProtocolException(ScimHttpStatusCodes.NotFound, null, "Resource not found.");

    // WHY: RFC 7644 section 3.13 lets a client name the protocol version in the segment before the resource
    // endpoint, and section 3.12 answers a version the provider does not support with invalidVers. Only version 2
    // exists; its segment is routed, so an unserved path behind it stays a 404.
    // https://www.rfc-editor.org/rfc/rfc7644.html#section-3.13
    private static bool UnsupportedVersion(
        string? path
    )
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        var slash = path.IndexOf('/', StringComparison.Ordinal);
        var segment = slash < 0
            ? path.AsSpan()
            : path.AsSpan(0, slash);

        return segment.Length >= 2
            && segment[0] == 'v'
            && segment[1..]
                .IndexOfAnyExceptInRange('0', '9')
            < 0
            && segment is not CurrentVersion;
    }
}
