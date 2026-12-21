namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimMembershipModel
{
    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix,
        IConventionEntityTypeBuilder resource
    )
    {
        var principal = (IMutableEntityType)resource.Metadata;
        var inventory = principal.GetProperty(nameof(ScimResourceRecord.InventoryDigest));
        inventory.IsNullable = false;
        var scoped = principal.AddKey([inventory, principal.GetProperty(nameof(ScimResourceRecord.StorageKey))]);
        ConfigureRelation<ScimGroupMemberRecord>("ScimGroupMembers", "GroupKey", "MemberKey");
        ConfigureRelation<ScimGroupAffiliationRecord>("ScimGroupAffiliations", "MemberKey", "GroupKey");
        var generation = Entity<ScimMembershipGeneration>("ScimMembershipGeneration");
        generation.PrimaryKey(["InventoryDigest"]);
        generation
            .RequiredProperty(
                typeof(ScimMembershipGeneration).GetStorageProperty(nameof(ScimMembershipGeneration.Revision)))
            .IsConcurrencyToken(true);

        void ConfigureRelation<T>(
            string table,
            string first,
            string second
        )
        {
            var entity = Entity<T>(table);
            KeyColumn(entity, first);
            KeyColumn(entity, second);
            var dependent = (IMutableEntityType)entity.Metadata;
            dependent.SetPrimaryKey(
            [
                dependent.GetProperty("InventoryDigest"), dependent.GetProperty(first),
                dependent.GetProperty(second),
            ]);

            entity.HasIndex(["InventoryDigest", second, first]);
            if (typeof(T) == typeof(ScimGroupMemberRecord))
            {
                entity.Property(
                    typeof(ScimGroupMemberRecord).GetStorageProperty(nameof(ScimGroupMemberRecord.ExactTypeBucket)));

                entity.HasIndex(["InventoryDigest", nameof(ScimGroupMemberRecord.ExactTypeBucket)]);
            }

            foreach (var column in new[] { first, second })
            {
                dependent.AddForeignKey(
                        [dependent.GetProperty("InventoryDigest"), dependent.GetProperty(column)],
                        scoped,
                        principal)
                    .DeleteBehavior = DeleteBehavior.Restrict;
            }
        }

        IConventionEntityTypeBuilder Entity<T>(
            string table
        )
        {
            var entity = builder.Entity(typeof(T), fromDataAnnotation: true)
                ?? throw new InvalidOperationException("The SCIM membership entity is excluded.");

            entity.ToTable(prefix + table, fromDataAnnotation: true);
            KeyColumn(entity, "InventoryDigest");

            return entity;
        }
    }

    private static void KeyColumn(
        IConventionEntityTypeBuilder entity,
        string name
    )
    {
        var property = entity.RequiredProperty(entity.Metadata.ClrType.GetStorageProperty(name));
        ((IMutableProperty)property.Metadata).IsNullable = false;
        property.HasMaxLength(64);
        property.IsUnicode(false);
        property.IsFixedLength(true);
        property.ValueGenerated(ValueGenerated.Never);
    }

    internal static void Validate(
        IReadOnlyModel model,
        string prefix
    )
    {
        foreach (var (type, table) in new[]
            {
                (typeof(ScimGroupMemberRecord), "ScimGroupMembers"),
                (typeof(ScimGroupAffiliationRecord), "ScimGroupAffiliations"),
            })
        {
            var entity = model.FindEntityType(type);
            if (entity?.GetScimTableName() != prefix + table
                || entity
                    .GetForeignKeys()
                    .Count(fk => fk.PrincipalEntityType.ClrType == typeof(ScimResourceRecord)
                        && fk.Properties[0].Name == "InventoryDigest")
                != 2)
            {
                throw new InvalidOperationException("The SCIM membership scope constraints are missing.");
            }
        }

        if (model
                .FindEntityType(typeof(ScimMembershipGeneration))
                ?.FindProperty("Revision")
                ?.IsConcurrencyToken
            != true)
        {
            throw new InvalidOperationException("The SCIM membership generation token is missing.");
        }
    }
}
