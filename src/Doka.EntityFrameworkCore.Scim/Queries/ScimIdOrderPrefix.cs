namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimIdOrderPrefix
{
    internal const string Name = "IdOrderPrefix";
    private const int HexLength = 256;

    internal static string Of(
        string key
    ) => key[..Math.Min(key.Length, HexLength)];

    internal static void InitializeTrackedValue(
        EntityEntry<ScimResourceRecord> entry
    )
    {
        if (entry.Metadata.FindProperty(Name) is null)
        {
            return;
        }

        // WHY: Detached snapshots omit shadow values. EF reads this generated prefix back between write batches.
        var prefix = entry.Property<string?>(Name);
        var value = Of(entry.Entity.IdSort);
        prefix.OriginalValue = value;
        prefix.CurrentValue = value;
        prefix.IsModified = false;
    }

    internal static void Configure(
        IConventionModel model
    )
    {
        var entity = (IMutableEntityType)model.RequiredEntityType(typeof(ScimResourceRecord));
        var prefix = entity.AddProperty(Name, typeof(string));
        prefix.SetValueConverter(typeof(ScimIdOrderPrefixConverter));
        prefix.SetColumnType("varbinary(128)");
        prefix.SetComputedColumnSql(ComputedSql(entity));
        prefix.SetIsStored(false);
        prefix.IsNullable = true;
        prefix.ValueGenerated = ValueGenerated.OnAddOrUpdate;
        entity.AddIndex([entity.GetProperty(nameof(ScimResourceRecord.InventoryDigest)), prefix]);
    }

    internal static void BindFinalColumn(
        IConventionModel model
    )
    {
        var entity = (IMutableEntityType)model.RequiredEntityType(typeof(ScimResourceRecord));
        var prefix = entity.GetProperty(Name);
        var expression = ComputedSql(entity);
        if (prefix.GetComputedColumnSql() != expression)
        {
            prefix.SetComputedColumnSql(expression);
        }
    }

    internal static void Validate(
        IModel model
    )
    {
        var entity = model.FindEntityType(typeof(ScimResourceRecord));
        var prefix = entity?.FindProperty(Name);
        if (entity is null
            || prefix is null
            || !prefix.IsShadowProperty()
            || prefix.ClrType != typeof(string)
            || !prefix.IsNullable
            || prefix.ValueGenerated != ValueGenerated.OnAddOrUpdate
            || prefix.GetTypeMapping()
                .Converter is not ScimIdOrderPrefixConverter
            || !string.Equals(prefix.GetColumnType(), "varbinary(128)", StringComparison.OrdinalIgnoreCase)
            || prefix.GetIsStored() != false
            || prefix.GetComputedColumnSql() != ComputedSql(entity)
            || !entity
                .GetIndexes()
                .Any(index => index is
                {
                    IsUnique: false,
                    Properties: [{ Name: nameof(ScimResourceRecord.InventoryDigest) }, { Name: Name }],
                }))
        {
            throw new InvalidOperationException(
                $"The SCIM model requires the generated binary {Name} projection and its inventory index.");
        }
    }

    private static string ComputedSql(
        IReadOnlyEntityType entity
    )
    {
        var table = StoreObjectIdentifier.Table(entity.RequiredTableName(), entity.GetSchema());
        var column = entity
            .GetProperty(nameof(ScimResourceRecord.IdSort))
            .RequiredColumnName(table)
            .Replace("`", "``", StringComparison.Ordinal);

        return $"UNHEX(LEFT(`{column}`, {HexLength}))";
    }
}
