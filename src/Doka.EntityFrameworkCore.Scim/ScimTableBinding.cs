namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimTableBinding
{
    private const string Logical = "Doka.Scim:LogicalTable";
    private const string Physical = "Doka.Scim:PhysicalTable";
    private const string Schema = "Doka.Scim:PhysicalSchema";

    internal static Dictionary<Type, string> Capture(
        IMutableModel model
    ) => model
        .GetEntityTypes()
        .Where(e => e.ClrType.Assembly == typeof(ScimModelBinding).Assembly
            && e.FindAnnotation(RelationalAnnotationNames.TableName)
                ?.Value is string)
        .ToDictionary(e => e.ClrType, e => e.RequiredTableName());

    internal static void RecordOverrides(
        IMutableModel model,
        Dictionary<Type, string> logicalTables
    )
    {
        foreach (var (type, logical) in logicalTables)
        {
            if (model.FindEntityType(type) is not { } entity
                || entity.GetTableName() is not { } physical
                || physical == logical
                || ((IConventionEntityType)entity).GetTableNameConfigurationSource() != ConfigurationSource.Explicit)
            {
                continue;
            }

            entity.SetAnnotation(Logical, logical);
            entity.SetAnnotation(Physical, physical);
            entity.SetAnnotation(Schema, entity.GetSchema());
        }
    }

    extension(
        IReadOnlyEntityType entity
    )
    {
        internal string? GetScimTableName()
        {
            var physical = entity.GetTableName();
            if (entity.FindAnnotation(Logical)
                    ?.Value is not string logical)
            {
                return physical;
            }

            if (physical
                != entity.FindAnnotation(Physical)
                    ?.Value as string
                || entity.GetSchema()
                != entity.FindAnnotation(Schema)
                    ?.Value as string)
            {
                throw new InvalidOperationException(
                    "The qualified SCIM table no longer matches the host model binding.");
            }

            return logical;
        }
    }
}
