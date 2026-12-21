namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Adds and checks the nonunique lookup indexes of the access paths of the store.</summary>
internal static class ScimAccessPathIndexes
{
    private const string MySql = "Doka.EntityFrameworkCore.MySql";
    private const string Postgres = "Npgsql.EntityFrameworkCore.PostgreSQL";
    private const string Sqlite = "Microsoft.EntityFrameworkCore.Sqlite";
    private const string RuntimeHashMethod = "Doka:Scim:PostgreSqlIndexMethod";
    private const string MethodAnnotation = "Npgsql:IndexMethod";
    private const string PrefixAnnotation = "Doka:MySql:IndexPrefixLength";

    private static readonly (Type Entity, string Property, int Length)[] s_accessPaths =
    [
        (typeof(ScimDeliveryMessage), nameof(ScimDeliveryMessage.OperationId), 64),
        (typeof(ScimRecoveryRecord), nameof(ScimRecoveryRecord.Stream), 64),
        (typeof(ScimSetDelivery), nameof(ScimSetDelivery.Transaction), 36),
    ];

    internal static void Configure(
        IConventionModel model,
        string? provider
    )
    {
        if (provider is not (MySql or Postgres or Sqlite))
        {
            return;
        }

        foreach (var (type, name, length) in s_accessPaths)
        {
            if (model.FindEntityType(type) is not IMutableEntityType entity
                || entity.FindProperty(name) is not { } property)
            {
                throw new InvalidOperationException(
                    $"The SCIM model requires the mapped property {type.Name}.{name} for the inventory lookup index.");
            }

            var index = entity.FindIndex([property]) ?? entity.AddIndex([property]);
            if (provider == MySql)
            {
                // WHY: Keep historical values intact when MySQL infers a bounded string type for an indexed property.
                property.SetColumnType("longtext");
                index.SetAnnotation(PrefixAnnotation, new[] { length });
            }
            else if (provider == Postgres
                && type == typeof(ScimSetDelivery))
            {
                index.SetAnnotation(MethodAnnotation, "hash");

                // WHY: Npgsql removes its design-time access method when emitting a runtime or compiled model.
                index.SetAnnotation(RuntimeHashMethod, "hash");
            }
        }
    }

    internal static void Validate(
        IModel model,
        string provider
    )
    {
        if (provider is not (MySql or Postgres or Sqlite))
        {
            return;
        }

        foreach (var (type, name, length) in s_accessPaths)
        {
            var entity = model.FindEntityType(type);
            if (entity?.FindProperty(name) is not { } property
                || entity.FindIndex([property]) is not { } index
                || index.IsUnique
                || !string.Equals(
                    property.GetColumnType(),
                    provider == MySql
                        ? "longtext"
                        : "text",
                    StringComparison.OrdinalIgnoreCase)
                || !HasAccessMethod(index, provider, type, length))
            {
                throw new InvalidOperationException(
                    "The SCIM model requires the nonunique inventory lookup index for "
                    + $"{type.Name}.{name} with its full text storage.");
            }
        }
    }

    private static bool HasAccessMethod(
        IIndex index,
        string provider,
        Type entity,
        int length
    ) => provider switch
    {
        MySql => index.FindAnnotation(PrefixAnnotation)
                ?.Value is IReadOnlyList<int> { Count: 1 } prefixes
            && prefixes[0] == length,
        Postgres when entity == typeof(ScimSetDelivery) => Equals(
                index.FindAnnotation(RuntimeHashMethod)
                    ?.Value,
                "hash")
            && (Equals(
                    index.FindAnnotation(MethodAnnotation)
                        ?.Value,
                    "hash")
                || (index is RuntimeIndex && index.FindAnnotation(MethodAnnotation) is null)),
        Postgres => index.FindAnnotation(MethodAnnotation)
            ?.Value is null or "btree",
        _ => true,
    };
}
