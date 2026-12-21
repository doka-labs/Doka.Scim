namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Reads model parts that the SCIM model configuration itself declares.</summary>
/// <remarks>
/// WHY: A missing part means another configuration overrode the SCIM model; the model build stops with the part
/// named instead of a null reference deeper in the configuration.
/// </remarks>
internal static class ScimModelRequirements
{
    extension(
        IConventionModelBuilder builder
    )
    {
        internal IConventionEntityTypeBuilder RequiredEntity(
            Type type,
            bool fromDataAnnotation
        ) => builder.Entity(type, fromDataAnnotation: fromDataAnnotation)
            ?? throw Overridden($"the entity {type.Name}");
    }

    extension(
        IConventionTypeBaseBuilder type
    )
    {
        internal IConventionPropertyBuilder RequiredProperty(
            MemberInfo member,
            bool fromDataAnnotation = false
        ) => type.Property(member, fromDataAnnotation: fromDataAnnotation)
            ?? throw Overridden($"the property {type.Metadata.ClrType.Name}.{member.Name}");
    }

    extension(
        IConventionEntityTypeBuilder entity
    )
    {
        internal IConventionIndexBuilder RequiredIndex(
            IReadOnlyList<string> properties,
            bool fromDataAnnotation = false
        ) => entity.HasIndex(properties, fromDataAnnotation: fromDataAnnotation)
            ?? throw Overridden($"an index on {entity.Metadata.ClrType.Name}");
    }

    extension(
        IReadOnlyEntityType entity
    )
    {
        internal IReadOnlyKey RequiredPrimaryKey() => entity.FindPrimaryKey()
            ?? throw Overridden($"the primary key of {entity.ClrType.Name}");

        internal string RequiredTableName() => entity.GetTableName()
            ?? throw Overridden($"the table of {entity.ClrType.Name}");
    }

    extension(
        IMutableEntityType entity
    )
    {
        internal IMutableKey RequiredPrimaryKey() => entity.FindPrimaryKey()
            ?? throw Overridden($"the primary key of {entity.ClrType.Name}");
    }

    extension(
        IReadOnlyProperty property
    )
    {
        internal string RequiredColumnName(
            in StoreObjectIdentifier table
        ) => property.GetColumnName(table)
            ?? throw Overridden($"the column of {property.DeclaringType.ClrType.Name}.{property.Name}");
    }

    extension(
        IModel model
    )
    {
        internal IEntityType RequiredEntityType(
            Type type
        ) => model.FindEntityType(type) ?? throw Overridden($"the entity {type.Name}");
    }

    extension(
        IConventionModel model
    )
    {
        internal IConventionEntityType RequiredEntityType(
            Type type
        ) => model.FindEntityType(type) ?? throw Overridden($"the entity {type.Name}");
    }

    private static InvalidOperationException Overridden(
        string part
    ) => new($"The SCIM model declares {part}, but the configured model lacks it.");
}
