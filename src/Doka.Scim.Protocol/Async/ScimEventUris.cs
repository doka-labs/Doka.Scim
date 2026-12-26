namespace Doka.Scim.Protocol.Async;

/// <summary>The SCIM security event URIs of RFC 9967.</summary>
[PublicAPI]
public static class ScimEventUris
{
    private const string Prefix = "urn:ietf:params:scim:event:";

    /// <summary>A resource was added to a feed.</summary>
    public const string FeedAdd = Prefix + "feed:add";

    /// <summary>A resource was removed from a feed.</summary>
    public const string FeedRemove = Prefix + "feed:remove";

    /// <summary>A resource was created; the event names the changed attributes.</summary>
    public const string CreateNotice = Prefix + "prov:create:notice";

    /// <summary>A resource was created; the event carries the full representation.</summary>
    public const string CreateFull = Prefix + "prov:create:full";

    /// <summary>A resource was replaced; the event names the changed attributes.</summary>
    public const string PutNotice = Prefix + "prov:put:notice";

    /// <summary>A resource was replaced; the event carries the full representation.</summary>
    public const string PutFull = Prefix + "prov:put:full";

    /// <summary>A resource was modified; the event names the changed attributes.</summary>
    public const string PatchNotice = Prefix + "prov:patch:notice";

    /// <summary>A resource was modified; the event carries the PATCH operations.</summary>
    public const string PatchFull = Prefix + "prov:patch:full";

    /// <summary>A resource was deleted.</summary>
    public const string Delete = Prefix + "prov:delete";

    /// <summary>A resource was activated.</summary>
    public const string Activate = Prefix + "prov:activate";

    /// <summary>A resource was deactivated.</summary>
    public const string Deactivate = Prefix + "prov:deactivate";

    /// <summary>An asynchronous request completed.</summary>
    public const string AsyncResponse = Prefix + "misc:asyncresp";

    private static readonly string[] s_classes = ["feed", "prov", "misc"];

    // WHY: RFC 9967 section 7.3 closes the list of classes and requires a name after the class. A URI outside the event
    // namespace of SCIM is not bound by that structure.
    internal static bool HasValidStructure(
        string uri
    )
    {
        if (!uri.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var parts = uri[Prefix.Length..]
            .Split(':');

        return parts.Length > 1 && s_classes.Contains(parts[0], StringComparer.Ordinal) && parts[1].Length > 0;
    }
}
