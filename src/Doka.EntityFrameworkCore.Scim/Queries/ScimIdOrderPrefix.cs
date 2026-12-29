namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimIdOrderPrefix
{
    private const string Name = nameof(ScimResourceRecord.IdOrderPrefix);
    private const int HexLength = 256;

    internal static string Of(
        string key
    ) => key[..Math.Min(key.Length, HexLength)];

    /// <summary>Tells whether the model of the context stores the prefix, which only MariaDB and MySQL do.</summary>
    internal static bool IsMapped(
        IReadOnlyModel model
    ) => model
        .FindEntityType(typeof(ScimResourceRecord))
        ?.FindProperty(Name) is not null;

    internal static void Configure(
        IConventionModel model
    )
    {
        var entity = (IMutableEntityType)model.RequiredEntityType(typeof(ScimResourceRecord));
        var prefix = entity.AddProperty(typeof(ScimResourceRecord).GetStorageProperty(Name));
        prefix.SetValueConverter(typeof(ScimIdOrderPrefixConverter));
        prefix.SetColumnType("varbinary(128)");
        prefix.IsNullable = false;
        entity.AddIndex([entity.GetProperty(nameof(ScimResourceRecord.InventoryDigest)), prefix]);
    }

    internal static void Validate(
        IModel model
    )
    {
        var entity = model.FindEntityType(typeof(ScimResourceRecord));
        var prefix = entity?.FindProperty(Name);
        if (entity is null
            || prefix is null
            || prefix.IsShadowProperty()
            || prefix.IsNullable
            || prefix.ValueGenerated != ValueGenerated.Never
            || prefix.GetTypeMapping()
                .Converter is not ScimIdOrderPrefixConverter
            || !string.Equals(prefix.GetColumnType(), "varbinary(128)", StringComparison.OrdinalIgnoreCase)
            || prefix.GetComputedColumnSql() is not null
            || !entity
                .GetIndexes()
                .Any(index => index is
                {
                    IsUnique: false,
                    Properties: [{ Name: nameof(ScimResourceRecord.InventoryDigest) }, { Name: Name }],
                }))
        {
            throw new InvalidOperationException(
                $"The SCIM model requires the binary {Name} column and its inventory index.");
        }
    }
}
