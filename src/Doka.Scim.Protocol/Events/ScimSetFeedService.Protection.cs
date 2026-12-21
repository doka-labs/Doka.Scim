namespace Doka.Scim.Protocol.Events;

public sealed partial class ScimSetFeedService
{
    internal string Open(
        ScimSetFeedGrant grant,
        bool incoming,
        ScimSetItem item
    ) => TryOpen(grant, incoming, item)
        ?? throw new ScimProtocolException(
            ScimHttpStatusCodes.Forbidden,
            null,
            "The original SET cannot be released under the current disclosure policy.");

    internal string? TryOpen(
        ScimSetFeedGrant grant,
        bool incoming,
        ScimSetItem item
    )
    {
        try
        {
            return Encoding.ASCII.GetString(
                ScimSetProtection
                    .Protector(_protection, grant.Feed, incoming, item.Id)
                    .Unprotect(item.ProtectedToken));
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
