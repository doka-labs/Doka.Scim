namespace Doka.Scim.Protocol.Async;

internal static class ScimCompletionCredentialPolicy
{
    // WHY: Hosts construct the credential record; a callback left null by a caller without nullable analysis
    // must read as unavailable instead of failing at release time.
    // ReSharper disable once RedundantAlwaysMatchSubpattern
    internal static bool Available(
        ScimAsyncGrant grant
    ) => grant.Credentials is { Authorize: not null } consent
        && !string.IsNullOrWhiteSpace(consent.Revision)
        && (grant.Encryption is not null || (consent.QualifiedConfidentialTransport && grant.CompletionFeed is null))
        && (grant.CompletionFeed is not { } feed
            || (!string.IsNullOrWhiteSpace(feed.DisclosureRevision)
                && !string.IsNullOrWhiteSpace(feed.ReceiverId)
                && feed.Scope.TenantId == grant.Scope.TenantId
                && feed.Scope.SourceId == grant.Scope.SourceId
                && feed.Issuer == grant.Issuer
                && feed.Audience == grant.Audience));

    internal static bool Allows(
        IServiceProvider services,
        ClaimsPrincipal caller,
        ScimAsyncGrant grant,
        ScimAsyncIntent intent,
        string schema,
        string attribute,
        bool historical,
        ScimProvisioningScope? reader = null
    )
    {
        if (!Available(grant)
            || grant.Credentials is not { } consent
            || !ScimNativeCredentialFields.IsNative(grant.ResourceType, schema, attribute))
        {
            return false;
        }

        var disclosure = services.GetService<IScimRepresentationDisclosure>();

        bool Allowed(
            ScimProvisioningScope scope
        ) => scope.CanReadField(schema, attribute)
            && scope.AllowsEnrollmentField(schema, attribute)
            && (!ScimDeviceSchemas.TryGetPairingSchema(grant.ResourceType, schema, out var parent, out _)
                || scope.CanReadSchema(parent.Id))
            && !string.IsNullOrWhiteSpace(disclosure?.GetRevision(scope, grant.ResourceType))
            && disclosure.CanReleaseNativeCredential(scope, grant.ResourceType, intent.SubjectId, schema, attribute);

        return Allowed(grant.Scope)
            && (grant.CompletionFeed is not { } feed || Allowed(feed.Scope))
            && (reader is null || Allowed(reader))
            && consent.Authorize(
                new ScimCompletionCredentialField(
                    caller,
                    grant,
                    intent.TransactionId,
                    intent.Method,
                    intent.SubjectId,
                    schema,
                    attribute,
                    historical));
    }
}
