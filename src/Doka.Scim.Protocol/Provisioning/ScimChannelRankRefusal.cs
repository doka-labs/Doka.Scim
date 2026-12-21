namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Refuses a different value of a lower rank on a field whose current value a higher rank wrote.</summary>
/// <remarks>
///     SCIM answers the refusal with 403, because RFC 7644 defines 409 only for version conflicts and duplicates.
///     The REST channel answers it with 409, and a file run reports the record as denied.
/// </remarks>
internal sealed class ScimChannelRankRefusal : ScimProtocolException
{
    internal ScimChannelRankRefusal() : base(
        ScimHttpStatusCodes.Forbidden,
        null,
        "A channel with a higher rank wrote the current value of an attribute.") { }
}
