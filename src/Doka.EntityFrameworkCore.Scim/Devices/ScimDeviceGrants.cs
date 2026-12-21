namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimDeviceGrants
{
    internal static bool Applies(
        ScimResourceTypeDefinition type
    ) => type.BaseSchema.Id == ScimDeviceSchemas.Device.Id || type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id;

    internal static string ActorKey(
        ScimProvisioningScope scope,
        string actor
    ) => ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, actor);

    internal static void StageCreate(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceRecord resource,
        ScimCreateSession session
    )
    {
        if (Applies(type))
        {
            session.Approve(
                db.Add(
                    new ScimDeviceGrant(storageKey: resource.StorageKey, actorKey: ActorKey(scope, scope.ActorId))
                    {
                        Creator = true,
                        Read = true,
                        Replace = true,
                        Patch = true,
                        Delete = true,
                    }));
        }
    }

    internal static IQueryable<string> Allowed(
        DbContext db,
        ScimProvisioningScope scope,
        ScimDeviceAccessMode mode
    )
    {
        var actor = ActorKey(scope, scope.ActorId);
        var held = db
            .Set<ScimDeviceCreatorHold>()
            .Where(row => row.Paused);

        var creators = db
            .Set<ScimDeviceGrant>()
            .Where(row => row.ActorKey == actor && !row.Paused);

        var bases = db
            .Set<ScimDeviceGrantBasis>()
            .Where(row => row.ActorKey == actor
                && !row.Paused
                && (!row.CreatorDerived || !held.Any(hold => hold.ActorKey == row.BasisKey)));

        return mode switch
        {
            ScimDeviceAccessMode.Read => creators
                .Where(row => row.Read)
                .Select(row => row.StorageKey)
                .Concat(
                    bases
                        .Where(row => row.Read)
                        .Select(row => row.StorageKey)),
            ScimDeviceAccessMode.Patch => creators
                .Where(row => row.Patch)
                .Select(row => row.StorageKey)
                .Concat(
                    bases
                        .Where(row => row.Patch)
                        .Select(row => row.StorageKey)),
            ScimDeviceAccessMode.Replace => creators
                .Where(row => row.Replace)
                .Select(row => row.StorageKey)
                .Concat(
                    bases
                        .Where(row => row.Replace)
                        .Select(row => row.StorageKey)),
            ScimDeviceAccessMode.Delete => creators
                .Where(row => row.Delete)
                .Select(row => row.StorageKey)
                .Concat(
                    bases
                        .Where(row => row.Delete)
                        .Select(row => row.StorageKey)),
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };
    }

    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix,
        IConventionEntityTypeBuilder resource
    )
    {
        var grants = Entity<ScimDeviceGrant>(builder, prefix + "ScimDeviceGrants", "StorageKey", "ActorKey");
        var bases = Entity<ScimDeviceGrantBasis>(
            builder,
            prefix + "ScimDeviceGrantBases",
            "StorageKey",
            "ActorKey",
            "BasisKey");

        bases.AddIndex([bases.GetProperty("ActorKey"), bases.GetProperty("StorageKey")]);
        bases.AddIndex([bases.GetProperty("BasisKey"), bases.GetProperty("ActorKey")]);
        var hold = Entity<ScimDeviceCreatorHold>(builder, prefix + "ScimDeviceCreatorHolds", "ActorKey");
        var holdRevision = typeof(ScimDeviceCreatorHold).GetStorageProperty(nameof(ScimDeviceCreatorHold.Revision));
        (hold.FindProperty(holdRevision.Name) ?? hold.AddProperty(holdRevision)).IsConcurrencyToken = true;
        var principal = (IMutableEntityType)resource.Metadata;
        bases.AddForeignKey([bases.GetProperty("StorageKey")], principal.RequiredPrimaryKey(), principal)
            .DeleteBehavior = DeleteBehavior.Cascade;

        grants.AddForeignKey([grants.GetProperty("StorageKey")], principal.RequiredPrimaryKey(), principal)
            .DeleteBehavior = DeleteBehavior.Cascade;

        grants.AddIndex([grants.GetProperty("ActorKey"), grants.GetProperty("StorageKey")]);
        var generations = Entity<ScimDeviceGrantGeneration>(builder, prefix + "ScimDeviceGrantGenerations", "ActorKey");
        var revision = typeof(ScimDeviceGrantGeneration).GetStorageProperty(nameof(ScimDeviceGrantGeneration.Revision));

        (generations.FindProperty(revision.Name) ?? generations.AddProperty(revision)).IsConcurrencyToken = true;
        Entity<ScimDeviceGrantChange>(builder, prefix + "ScimDeviceGrantChanges", "ActorKey", "Revision");
    }

    internal static void Validate(
        IReadOnlyModel model,
        string prefix
    )
    {
        var creators = model.FindEntityType(typeof(ScimDeviceGrant));
        var revisions = model.FindEntityType(typeof(ScimDeviceGrantGeneration));
        var decisions = model.FindEntityType(typeof(ScimDeviceGrantChange));
        var bases = model.FindEntityType(typeof(ScimDeviceGrantBasis));
        var hold = model.FindEntityType(typeof(ScimDeviceCreatorHold));
        if (creators?.GetScimTableName() != prefix + "ScimDeviceGrants"
            || creators.FindPrimaryKey()
                ?.Properties is not [{ Name: "StorageKey" }, { Name: "ActorKey" }]
            || !HasStorageProperties<ScimDeviceGrant>(creators)
            || revisions?.GetScimTableName() != prefix + "ScimDeviceGrantGenerations"
            || revisions.FindPrimaryKey()
                ?.Properties is not [{ Name: "ActorKey" }]
            || revisions.FindProperty("Revision")
                ?.IsConcurrencyToken
            != true
            || decisions?.GetScimTableName() != prefix + "ScimDeviceGrantChanges"
            || decisions.FindPrimaryKey()
                ?.Properties is not [{ Name: "ActorKey" }, { Name: "Revision" }]
            || !HasStorageProperties<ScimDeviceGrantChange>(decisions)
            || bases?.GetScimTableName() != prefix + "ScimDeviceGrantBases"
            || bases.FindPrimaryKey()
                ?.Properties is not [{ Name: "StorageKey" }, { Name: "ActorKey" }, { Name: "BasisKey" }]
            || !bases
                .GetForeignKeys()
                .Any(fk => fk.PrincipalEntityType.ClrType == typeof(ScimResourceRecord)
                    && fk is { Properties: [{ Name: "StorageKey" }], DeleteBehavior: DeleteBehavior.Cascade })
            || !bases
                .GetIndexes()
                .Any(index => index.Properties is [{ Name: "ActorKey" }, { Name: "StorageKey" }])
            || !bases
                .GetIndexes()
                .Any(index => index.Properties is [{ Name: "BasisKey" }, { Name: "ActorKey" }])
            || !HasStorageProperties<ScimDeviceGrantBasis>(bases)
            || hold?.GetScimTableName() != prefix + "ScimDeviceCreatorHolds"
            || hold.FindPrimaryKey()
                ?.Properties is not [{ Name: "ActorKey" }]
            || hold.FindProperty("Revision")
                ?.IsConcurrencyToken
            != true
            || !HasStorageProperties<ScimDeviceCreatorHold>(hold))
        {
            throw new InvalidOperationException("The SCIM device grant or creator lifecycle model is stale.");
        }
    }

    private static bool HasStorageProperties<T>(
        IReadOnlyEntityType entity
    ) => typeof(T)
        .GetProperties(ScimStorageMetadataConvention.Members | BindingFlags.DeclaredOnly)
        .Where(property => property.GetMethod?.IsAssembly == true && property.SetMethod is not null)
        .All(property => entity.FindProperty(property.Name) is not null);

    private static IMutableEntityType Entity<T>(
        IConventionModelBuilder model,
        string table,
        params string[] keys
    )
    {
        var entity = model.Entity(typeof(T), fromDataAnnotation: true)
            ?? throw new InvalidOperationException("The device grant table is excluded.");

        entity.ToTable(table, fromDataAnnotation: true);
        var mutable = (IMutableEntityType)entity.Metadata;
        foreach (var name in keys)
        {
            var property = entity.RequiredProperty(typeof(T).GetStorageProperty(name));
            if (property.Metadata.ClrType == typeof(string))
            {
                property.HasMaxLength(64);
                property.IsUnicode(false);
                property.IsFixedLength(true);
            }

            property.ValueGenerated(ValueGenerated.Never);
            ((IMutableProperty)property.Metadata).IsNullable = false;
        }

        mutable.SetPrimaryKey(
            keys
                .Select(mutable.GetProperty)
                .ToArray());

        return mutable;
    }
}
