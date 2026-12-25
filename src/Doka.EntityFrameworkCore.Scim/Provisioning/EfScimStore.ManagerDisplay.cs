namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    private async Task<ScimResourceSnapshot> ProjectCallerAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceSnapshot snapshot,
        bool forCompletion,
        CancellationToken cancellationToken
    )
    {
        snapshot = await ScimChannelState
            .ViewAsync(_context, scope, snapshot, cancellationToken)
            .ConfigureAwait(false);

        var selected = forCompletion
            ? _devices.ForCompletion(scope, type, snapshot)
            : _devices.ForCaller(scope, type, snapshot);

        var reader = forCompletion
            ? scope.CreateCompletionReadScope()
            : scope;

        var visible = await WithManagerDisplayAsync(reader, type, selected, cancellationToken)
            .ConfigureAwait(false);

        return ScimGrantedSnapshot.Project(visible, reader, type);
    }

    private async Task<ScimResourceSnapshot> WithManagerDisplayAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceSnapshot snapshot,
        CancellationToken cancellationToken
    )
    {
        var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
        var user = ScimManagerDisplayReader.Target(scope, type, scope.CanReadField);
        if (user is null
            || !snapshot.Resource.TryGetProperty(enterprise, out var fields)
            || !fields.TryGetProperty(ScimAttributeNames.Manager, out var manager)
            || manager.ValueKind != JsonValueKind.Object)
        {
            return snapshot;
        }

        var id = String(manager, ScimAttributeNames.Value);
        if (id is null
            && String(manager, ScimAttributeNames.Ref) is { } reference)
        {
            id = ReferenceEvaluator(scope, type)
                .References
                .GetLocalResourceId(reference, user.Name);
        }

        var authorize = scope.ManagerDisplayAccess
            ?? throw new InvalidOperationException("Manager display reads run only with a configured access check.");

        if (string.IsNullOrEmpty(id)
            || !await authorize(user, id, cancellationToken)
                .ConfigureAwait(false))
        {
            return snapshot;
        }

        string? display;
        if (type.Name == user.Name
            && snapshot
                .Resource
                .GetProperty(ScimAttributeNames.Id)
                .ValueEquals(id))
        {
            if (!type.MatchesCollection(user.Name, user.Endpoint, user.BaseSchema.Id))
            {
                throw ScimReferenceSource.EndpointMismatch();
            }

            display = String(snapshot.Resource, ScimAttributeNames.DisplayName);
        }
        else
        {
            display = await ScimManagerDisplayReader
                .ReadNameAsync(_context, scope.TenantId, scope.SourceId, user, id, cancellationToken)
                .ConfigureAwait(false);
        }

        if (string.IsNullOrEmpty(display)
            || !await authorize(user, id, cancellationToken)
                .ConfigureAwait(false))
        {
            return snapshot;
        }

        var document = ScimJsonValues.Object(snapshot.Resource);
        document
            .RequiredMember(enterprise)
            .RequiredMember(ScimAttributeNames.Manager)[ScimAttributeNames.DisplayName] = display;

        return snapshot with { Resource = JsonSerializer.SerializeToElement(document) };
    }
}
