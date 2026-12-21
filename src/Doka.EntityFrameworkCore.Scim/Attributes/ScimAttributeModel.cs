namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimAttributeModel
{
    private const string TableSuffix = "ScimAttributeValues";

    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix,
        IConventionEntityTypeBuilder resource
    )
    {
        ScimUniquePolicy.Configure(builder, prefix);
        ScimAttributeClaim.Configure(builder, prefix, resource);
        ScimReferenceSource.Configure(builder, prefix);
        var entity = builder.Entity(typeof(ScimAttributeRecord), fromDataAnnotation: true)
            ?? throw new InvalidOperationException("The SCIM attribute entity is excluded from the model.");

        entity.ToTable(prefix + TableSuffix, fromDataAnnotation: true);
        foreach (var name in new[] { nameof(ScimAttributeRecord.StorageKey), nameof(ScimAttributeRecord.FieldKey) })
        {
            var property = entity.RequiredProperty(typeof(ScimAttributeRecord).GetStorageProperty(name));
            property.HasMaxLength(64);
            property.IsUnicode(false);
            property.IsFixedLength(true);
            property.ValueGenerated(ValueGenerated.Never);
        }

        var manager = entity.RequiredProperty(
            typeof(ScimAttributeRecord).GetStorageProperty(nameof(ScimAttributeRecord.ManagerTargetKey)));

        manager.HasMaxLength(64);
        manager.IsUnicode(false);
        entity.HasIndex([nameof(ScimAttributeRecord.FieldKey), nameof(ScimAttributeRecord.ManagerTargetKey)]);

        entity
            .RequiredProperty(typeof(ScimAttributeRecord).GetStorageProperty(nameof(ScimAttributeRecord.NodeNumber)))
            .ValueGenerated(ValueGenerated.Never);

        var key = entity.PrimaryKey(
                    [nameof(ScimAttributeRecord.StorageKey), nameof(ScimAttributeRecord.NodeNumber)],
                    fromDataAnnotation: true)
                ?.Metadata
            ?? throw new InvalidOperationException(
                "The SCIM model declares the attribute key, but the configured model lacks it.");

        var storage = entity.Metadata.GetProperty(nameof(ScimAttributeRecord.StorageKey));
        var parent = entity.RequiredProperty(
                typeof(ScimAttributeRecord).GetStorageProperty(nameof(ScimAttributeRecord.ParentNumber)))
            .Metadata;

        var dependent = (IMutableEntityType)entity.Metadata;
        dependent.AddForeignKey(
                [(IMutableProperty)storage],
                (IMutableKey)resource.Metadata.RequiredPrimaryKey(),
                (IMutableEntityType)resource.Metadata)
            .DeleteBehavior = DeleteBehavior.Restrict;

        dependent.AddForeignKey([(IMutableProperty)storage, (IMutableProperty)parent], (IMutableKey)key, dependent)
            .DeleteBehavior = DeleteBehavior.Restrict;

        entity.HasIndex(
        [
            nameof(ScimAttributeRecord.FieldKey), nameof(ScimAttributeRecord.IsSortOccurrence),
            nameof(ScimAttributeRecord.ScalarSortBucket),
        ]);

        entity.HasIndex([nameof(ScimAttributeRecord.FieldKey), nameof(ScimAttributeRecord.StorageKey)]);
    }

    internal static void Validate(
        IReadOnlyModel model,
        string prefix
    )
    {
        ScimReferenceSource.Validate(model, prefix);
        var entity = model.FindEntityType(typeof(ScimAttributeRecord));
        var policy = model.FindEntityType(typeof(ScimUniquePolicy));
        if (policy?.GetScimTableName() != prefix + ScimUniquePolicy.TableSuffix
            || policy.FindPrimaryKey()
                ?.Properties is not [{ Name: nameof(ScimUniquePolicy.PolicyKey) }]
            || !ScimAttributeClaim.Valid(model, prefix)
            || entity?.GetScimTableName() != prefix + TableSuffix
            || entity.FindPrimaryKey()
                    ?.Properties is not
                [{ Name: nameof(ScimAttributeRecord.StorageKey) }, { Name: nameof(ScimAttributeRecord.NodeNumber) }]
            || !entity
                .GetIndexes()
                .Any(index => index.Properties is
                [
                    { Name: nameof(ScimAttributeRecord.FieldKey) },
                    { Name: nameof(ScimAttributeRecord.ManagerTargetKey) },
                ])
            || entity
                .GetForeignKeys()
                .All(fk => fk.PrincipalEntityType.ClrType != typeof(ScimResourceRecord))
            || !entity
                .GetForeignKeys()
                .Any(fk => fk.PrincipalEntityType == entity
                    && fk.Properties is
                    [
                        { Name: nameof(ScimAttributeRecord.StorageKey) },
                        { Name: nameof(ScimAttributeRecord.ParentNumber) },
                    ]))
        {
            throw new InvalidOperationException("The SCIM typed attribute storage model is incomplete.");
        }
    }
}
