namespace Doka.Scim.Protocol.Provisioning;

public sealed partial class ScimProvisioningScope
{
    private CompletionGrants? _completion;

    internal Func<ScimResourceSnapshot, CancellationToken, Task>? CompletionCheck => _completion?.Revalidate;

    internal ScimProvisioningScope CompletionReadScope
    {
        get
        {
            if (_completion is not { } grants)
            {
                return this;
            }

            var grant = grants.Operation;
            var feed = grants.Feed;
            var view = (ScimProvisioningScope)MemberwiseClone();
            view._completion = null;
            view.RelatedIds = IntersectTargets(IntersectTargets(RelatedIds, grant.RelatedIds), feed?.RelatedIds);
            view._schemaRead = schema
                => CanReadSchema(schema) && grant.CanReadSchema(schema) && (feed?.CanReadSchema(schema) ?? true);

            view._canRead = (schema, path) => _canRead(schema, path)
                && grant._canRead(schema, path)
                && (feed?._canRead(schema, path) ?? true);

            if (grant.EnrollmentFieldVisible is not null
                || feed?.EnrollmentFieldVisible is not null)
            {
                view.EnrollmentFieldVisible = path => (EnrollmentFieldVisible?.Invoke(path) ?? true)
                    && (grant.EnrollmentFieldVisible?.Invoke(path) ?? true)
                    && (feed?.EnrollmentFieldVisible?.Invoke(path) ?? true);
            }

            if (ManagerDisplayAccess is { } source)
            {
                view.ManagerDisplayAccess = async (type, id, cancellationToken)
                    => await AllowsManagerAsync(grant, type, id, cancellationToken)
                        .ConfigureAwait(false)
                    && (feed is null
                        || await AllowsManagerAsync(feed, type, id, cancellationToken)
                            .ConfigureAwait(false))
                    && await source(type, id, cancellationToken)
                        .ConfigureAwait(false);
            }

            return view;
        }
    }

    internal ScimProvisioningScope WithCompletionReadScope(
        ScimProvisioningScope grant,
        ScimProvisioningScope? feed = null,
        Func<string, string, bool>? credential = null,
        Func<ScimResourceSnapshot, CancellationToken, Task>? revalidate = null
    )
    {
        ArgumentNullException.ThrowIfNull(grant);
        if (grant.TenantId != TenantId
            || grant.SourceId != SourceId
            || grant.ActorId != ActorId
            || (feed is not null && (feed.TenantId != TenantId || feed.SourceId != SourceId)))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "The completion scope does not match the provisioning inventory.");
        }

        var copy = (ScimProvisioningScope)MemberwiseClone();
        copy._completion = new CompletionGrants(grant, feed, credential, revalidate);

        return copy;
    }

    internal bool AllowsCompletionCredential(
        string schema,
        string attribute
    ) => _completion?.Credential?.Invoke(schema, attribute) == true;

    private static ImmutableHashSet<string>? IntersectTargets(
        ImmutableHashSet<string>? left,
        ImmutableHashSet<string>? right
    )
    {
        if (left is null)
        {
            return right;
        }

        return right is null
            ? left
            : left.Intersect(right);
    }

    private static Task<bool> AllowsManagerAsync(
        ScimProvisioningScope recipient,
        ScimResourceTypeDefinition type,
        string id,
        CancellationToken cancellationToken
    )
    {
        var schema = type.BaseSchema.Id;

        return recipient.CanReadField(schema, ScimAttributeNames.Id)
            && recipient.CanReadField(schema, ScimAttributeNames.Schemas)
            && recipient.CanReadField(schema, ScimAttributeNames.DisplayName)
                ? recipient.ManagerDisplayAccess?.Invoke(type, id, cancellationToken) ?? Task.FromResult(true)
                : Task.FromResult(false);
    }

    private sealed record CompletionGrants(
        ScimProvisioningScope Operation,
        ScimProvisioningScope? Feed,
        Func<string, string, bool>? Credential,
        Func<ScimResourceSnapshot, CancellationToken, Task>? Revalidate
    );
}
