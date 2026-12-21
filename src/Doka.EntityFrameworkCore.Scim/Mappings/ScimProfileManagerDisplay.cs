namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimProfileManagerDisplay
{
    internal static bool Selects<T>(
        ScimProfileProjection<T> projection,
        string destination
    )
        where T : class
    {
        var source = projection.Find(destination)
            .Source;

        return source.Extension == ScimIdentitySchemas.EnterpriseUser.Id
            && source is { Root: ScimAttributeNames.Manager, Child: null or ScimAttributeNames.DisplayName };
    }

    internal static async Task<JsonElement> ReadAsync(
        DbContext db,
        ScimProvisioningScope actor,
        ScimProfileManagerRecipient recipient,
        string source,
        ScimResourceTypeDefinition type,
        JsonElement document,
        IScimProfileManagerAccess? access,
        CancellationToken cancellationToken
    )
    {
        var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
        if (document.ValueKind != JsonValueKind.Object
            || !document.TryGetProperty(enterprise, out var extension)
            || !extension.TryGetProperty(ScimAttributeNames.Manager, out var manager)
            || manager.ValueKind != JsonValueKind.Object)
        {
            return document;
        }

        document = WithoutManagerDisplay(document, manager);
        if (access is null
            || !actor.CanReadField(enterprise, ScimAttributeNames.Manager)
            || !actor.CanReadField(enterprise, ScimAttributePaths.ManagerDisplayName))
        {
            return document;
        }

        var target = ManagerType(actor, source, type);
        if (target is null)
        {
            return document;
        }

        var id = await ManagerIdAsync(
                db,
                actor,
                source,
                type,
                target,
                manager,
                cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrEmpty(id))
        {
            return document;
        }

        var employee = document
            .GetProperty(ScimAttributeNames.Id)
            .GetRequiredString();

        var lookup = new ManagerLookup(
            actor,
            recipient,
            source,
            access,
            employee,
            target,
            id);

        if (!await lookup
            .AllowedAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            return document;
        }

        var display = await DisplayNameAsync(
                db,
                actor.TenantId,
                source,
                type,
                target,
                document,
                employee,
                id,
                cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrEmpty(display)
            || !await lookup
                .AllowedAsync(cancellationToken)
                .ConfigureAwait(false))
        {
            return document;
        }

        var copy = ScimJsonValues.Object(document);
        copy
            .RequiredMember(enterprise)
            .RequiredMember(ScimAttributeNames.Manager)[ScimAttributeNames.DisplayName] = display;

        return JsonSerializer.SerializeToElement(copy);
    }

    /// <summary>Returns the manager id from its value or, failing that, from its reference resolved against the
    /// source's service base.</summary>
    private static async Task<string?> ManagerIdAsync(
        DbContext db,
        ScimProvisioningScope actor,
        string source,
        ScimResourceTypeDefinition type,
        ScimResourceTypeDefinition target,
        JsonElement manager,
        CancellationToken cancellationToken
    )
    {
        var id = manager.TryGetProperty(ScimAttributeNames.Value, out var value)
            ? value.GetString()
            : null;

        if (id is not null
            || !manager.TryGetProperty(ScimAttributeNames.Ref, out var reference)
            || reference.GetString() is not { } uri)
        {
            return id;
        }

        var serviceBase = actor.ServiceBase;
        if (source != actor.SourceId
            || serviceBase is null)
        {
            var inventory = ScimIdentityReservation.KeyFor(actor.TenantId, source, string.Empty);
            var configured = await db
                .Set<ScimReferenceSource>()
                .AsNoTracking()
                .Where(r => r.InventoryDigest == inventory)
                .Select(r => r.ServiceBase)
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            serviceBase = configured is null
                ? null
                : new Uri(configured);
        }

        return ScimTypedScalarPredicate
            .References(serviceBase, type, actor.EffectiveReferenceTypes)
            .GetLocalResourceId(uri, target.Name);
    }

    /// <summary>Reads the manager's display name, taking it from the document itself when the employee is their
    /// own manager.</summary>
    private static async Task<string?> DisplayNameAsync(
        DbContext db,
        string tenant,
        string source,
        ScimResourceTypeDefinition type,
        ScimResourceTypeDefinition target,
        JsonElement document,
        string employee,
        string id,
        CancellationToken cancellationToken
    )
    {
        if (type.Name != target.Name
            || employee != id)
        {
            return await ScimManagerDisplayReader
                .ReadNameAsync(db, tenant, source, target, id, cancellationToken)
                .ConfigureAwait(false);
        }

        if (!type.MatchesCollection(target.Name, target.Endpoint, target.BaseSchema.Id))
        {
            throw ScimReferenceSource.EndpointMismatch();
        }

        return document.TryGetProperty(ScimAttributeNames.DisplayName, out var self)
            ? self.GetString()
            : null;
    }

    private static JsonElement WithoutManagerDisplay(
        JsonElement document,
        JsonElement manager
    )
    {
        if (!manager.TryGetProperty(ScimAttributeNames.DisplayName, out _))
        {
            return document;
        }

        var clean = ScimJsonValues.Object(document);
        clean
            .RequiredMember(ScimIdentitySchemas.EnterpriseUser.Id)
            .RequiredMember(ScimAttributeNames.Manager)
            .AsObject()
            .Remove(ScimAttributeNames.DisplayName);

        return JsonSerializer.SerializeToElement(clean);
    }

    private static ScimResourceTypeDefinition? ManagerType(
        ScimProvisioningScope actor,
        string source,
        ScimResourceTypeDefinition type
    ) => source != actor.SourceId
        && type.Name == ScimResourceTypeNames.User
        && type.BaseSchema.Id == ScimIdentitySchemas.User.Id
            ? type
            : actor.MembershipTypes.FirstOrDefault(candidate
                => candidate.Name == ScimResourceTypeNames.User
                && candidate.BaseSchema.Id == ScimIdentitySchemas.User.Id);

    /// <summary>The employee and manager pair whose display the actor and the host access policy must both
    /// allow.</summary>
    private sealed record ManagerLookup(
        ScimProvisioningScope Actor,
        ScimProfileManagerRecipient Recipient,
        string Source,
        IScimProfileManagerAccess Access,
        string Employee,
        ScimResourceTypeDefinition Target,
        string Id
    )
    {
        internal async Task<bool> AllowedAsync(
            CancellationToken cancellationToken
        ) => (Source != Actor.SourceId
                || Actor.ManagerDisplayAccess is null
                || await Actor
                    .ManagerDisplayAccess(Target, Id, cancellationToken)
                    .ConfigureAwait(false))
            && await Access
                .CanReadAsync(
                    Actor,
                    Recipient,
                    Source,
                    Employee,
                    Target,
                    Id,
                    cancellationToken)
                .ConfigureAwait(false);
    }
}
