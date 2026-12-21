namespace Doka.Scim.Protocol.Events;

internal static class ScimOutboundSubject
{
    internal static ScimSetEventPolicy? ForFeed(
        ScimSetFeedGrant grant,
        string uri
    )
    {
        if (grant.EventPolicy?.SelectOutboundIdentifiers is null)
        {
            return grant.EventPolicy;
        }

        var scope = grant.Feed.Scope;
        var type = ScimServiceBase.ResolveSubjectType(uri, scope.MembershipTypes, scope.ServiceBase);

        return ScimOutboundIdentifiers.Bind(grant.EventPolicy, type, scope);
    }

    internal static void AuthorizeOriginal(
        ScimSetFeedGrant grant,
        JsonElement subject
    )
    {
        var uri = subject
            .GetProperty(ScimSubjectIdentifiers.Uri)
            .GetRequiredString();

        JsonObject? allowed = null;
        foreach (var member in subject.EnumerateObject())
        {
            if (member.Name is ScimSubjectIdentifiers.Format or ScimSubjectIdentifiers.Uri)
            {
                continue;
            }

            allowed ??= ForFeed(grant, uri)
                ?.SelectOutboundIdentifiers
                ?.Invoke(uri);

            if (allowed is null
                || !allowed.TryGetPropertyValue(member.Name, out var value)
                || value is null
                || !JsonElement.DeepEquals(member.Value, JsonSerializer.SerializeToElement(value)))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.Forbidden,
                    null,
                    "The subject identifier is unavailable for this feed.");
            }
        }
    }

    /// <summary>Binds the release of additional subject identifiers to the type, the scope and the recipient.</summary>
    internal static ScimSetEventPolicy? Bind(
        ScimSetEventPolicy? policy,
        ScimResourceTypeDefinition? type,
        ScimProvisioningScope scope,
        ScimPublicationTarget target
    ) => ScimOutboundIdentifiers.Bind(policy, type, scope, (target.AllowsSchema, target.AllowsField));
}
