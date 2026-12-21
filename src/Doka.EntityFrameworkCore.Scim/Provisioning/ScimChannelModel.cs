namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Maps the field origins and the channel versions of resources.</summary>
internal static class ScimChannelModel
{
    private const string OriginTable = "ScimFieldOrigins";
    private const string VersionTable = "ScimChannelVersions";

    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix,
        IConventionEntityTypeBuilder resource
    )
    {
        var origin = Entity<ScimFieldOriginRecord>(builder, prefix + OriginTable);
        Fixed(origin, nameof(ScimFieldOriginRecord.StorageKey));
        Fixed(origin, nameof(ScimFieldOriginRecord.FieldKey));
        Channel(origin, nameof(ScimFieldOriginRecord.ChannelId));
        Key(origin, resource, nameof(ScimFieldOriginRecord.StorageKey), nameof(ScimFieldOriginRecord.FieldKey));

        var version = Entity<ScimChannelVersionRecord>(builder, prefix + VersionTable);
        Fixed(version, nameof(ScimChannelVersionRecord.StorageKey));
        Fixed(version, nameof(ScimChannelVersionRecord.VersionToken));
        Channel(version, nameof(ScimChannelVersionRecord.ChannelId));
        Key(version, resource, nameof(ScimChannelVersionRecord.StorageKey), nameof(ScimChannelVersionRecord.ChannelId));

        version.HasIndex([nameof(ScimChannelVersionRecord.ChannelId), nameof(ScimChannelVersionRecord.VersionToken)]);
        Fixed(resource, nameof(ScimResourceRecord.ChannelBaseVersionToken));
    }

    internal static void Validate(
        IReadOnlyModel model,
        string prefix
    )
    {
        Check<ScimFieldOriginRecord>(
            model,
            prefix + OriginTable,
            nameof(ScimFieldOriginRecord.StorageKey),
            nameof(ScimFieldOriginRecord.FieldKey));

        Check<ScimChannelVersionRecord>(
            model,
            prefix + VersionTable,
            nameof(ScimChannelVersionRecord.StorageKey),
            nameof(ScimChannelVersionRecord.ChannelId));
    }

    private static IConventionEntityTypeBuilder Entity<T>(
        IConventionModelBuilder builder,
        string table
    )
    {
        var entity = builder.Entity(typeof(T), fromDataAnnotation: true)
            ?? throw new InvalidOperationException("A SCIM channel entity is excluded from the model.");

        entity.ToTable(table, fromDataAnnotation: true);

        return entity;
    }

    private static void Fixed(
        IConventionEntityTypeBuilder entity,
        string name
    )
    {
        var property = Column(entity, name);
        property.HasMaxLength(64);
        property.IsUnicode(false);
        property.IsFixedLength(true);
        property.ValueGenerated(ValueGenerated.Never);
    }

    private static void Channel(
        IConventionEntityTypeBuilder entity,
        string name
    )
    {
        var property = Column(entity, name);
        property.HasMaxLength(ScimProvisioningScope.MaximumChannelIdLength);
        property.ValueGenerated(ValueGenerated.Never);
    }

    private static void Key(
        IConventionEntityTypeBuilder entity,
        IConventionEntityTypeBuilder resource,
        string storage,
        string second
    )
    {
        var dependent = (IMutableEntityType)entity.Metadata;
        var columns = new[] { Find(dependent, storage), Find(dependent, second) };
        foreach (var column in columns)
        {
            column.IsNullable = false;
        }

        dependent.SetPrimaryKey(columns);
        var principal = (IMutableEntityType)resource.Metadata;
        var key = principal.FindPrimaryKey()
            ?? throw new InvalidOperationException("The SCIM resource entity has no key.");

        dependent.AddForeignKey([columns[0]], key, principal)
            .DeleteBehavior = DeleteBehavior.Restrict;
    }

    private static IConventionPropertyBuilder Column(
        IConventionEntityTypeBuilder entity,
        string name
    ) => entity.Property(
            entity.Metadata.ClrType.GetProperty(name)
            ?? throw new InvalidOperationException("A SCIM channel column is missing."))
        ?? throw new InvalidOperationException("A SCIM channel column is excluded from the model.");

    private static IMutableProperty Find(
        IMutableEntityType entity,
        string name
    ) => entity.FindProperty(name) ?? throw new InvalidOperationException("A SCIM channel key column is missing.");

    private static void Check<T>(
        IReadOnlyModel model,
        string table,
        string storage,
        string second
    )
    {
        var entity = model.FindEntityType(typeof(T));
        if (entity?.GetScimTableName() != table
            || entity
                .FindPrimaryKey()
                ?.Properties
                .Select(property => property.Name)
                .SequenceEqual([storage, second])
            != true
            || !entity
                .GetForeignKeys()
                .Any(fk => fk.PrincipalEntityType.ClrType == typeof(ScimResourceRecord)
                    && fk.Properties is [{ } column]
                    && column.Name == storage))
        {
            throw new InvalidOperationException("The SCIM channel model is incomplete or bound to another prefix.");
        }
    }
}
