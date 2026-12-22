namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR identity for the order of the stored case-exact sort keys in a host EF model.</summary>
/// <remarks>A database without this row stores its keys in code point order.</remarks>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimTextOrderRecord : IScimStorageMetadata
{
    private const int SingleKey = 1;

    internal ScimTextOrderRecord() { }

    internal int Key { get; init; }
    internal ScimTextOrder TextOrder { get; init; }

    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix
    )
    {
        var entity = builder.RequiredEntity(typeof(ScimTextOrderRecord), fromDataAnnotation: true);
        entity.ToTable(prefix + "ScimTextOrders", fromDataAnnotation: true);
        entity
            .RequiredProperty(typeof(ScimTextOrderRecord).GetStorageProperty(nameof(Key)))
            .ValueGenerated(ValueGenerated.Never, fromDataAnnotation: true);

        entity.RequiredProperty(typeof(ScimTextOrderRecord).GetStorageProperty(nameof(TextOrder)));
        entity.PrimaryKey([nameof(Key)], fromDataAnnotation: true);
    }

    /// <summary>Rejects a search whose configured order differs from the order of the stored keys.</summary>
    internal static async Task RequireForSearchAsync(
        DbContext db,
        CancellationToken cancellationToken
    )
    {
        var configured = ScimTextOrderOptions.Of(db);
        var stored = await ReadAsync(db.Set<ScimTextOrderRecord>(), cancellationToken)
            .ConfigureAwait(false);

        if ((stored ?? ScimTextOrder.CodePoint) == configured)
        {
            return;
        }

        // WHY: The first write records the order, so an empty store has none that could differ.
        if (stored is not null
            || await db
                .Set<ScimResourceRecord>()
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false))
        {
            throw Mismatch();
        }
    }

    /// <summary>
    ///     Reads the stored order and keeps it unchanged until the transaction ends; returns null when the database
    ///     has no row.
    /// </summary>
    internal static Task<ScimTextOrder?> ReadSharedAsync(
        DbContext db,
        CancellationToken cancellationToken
    ) => ReadAsync(
        ScimRowLocking.Shared(
            db,
            db
                .Set<ScimTextOrderRecord>()
                .Where(row => row.Key == SingleKey)),
        cancellationToken);

    /// <summary>Records the order at once, so its row is locked before the transaction reads any resource.</summary>
    internal static async Task RecordAsync(
        DbContext db,
        ScimTextOrder order,
        CancellationToken cancellationToken
    )
    {
        if (order == ScimTextOrder.CodePoint)
        {
            await db
                .Set<ScimTextOrderRecord>()
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);

            return;
        }

        var entity = db.Model.RequiredEntityType(typeof(ScimTextOrderRecord));
        var table = StoreObjectIdentifier.Table(entity.RequiredTableName(), entity.GetSchema());
        var sql = db.GetService<ISqlGenerationHelper>();

        string Column(
            string property
        ) => sql.DelimitIdentifier(
            entity
                .GetProperty(property)
                .RequiredColumnName(table));

        var target = sql.DelimitIdentifier(table.Name, table.Schema);
        var columns = $"{Column(nameof(Key))}, {Column(nameof(TextOrder))}";
        var command = $"INSERT INTO {target} ({columns}) VALUES ({{0}}, {{1}})";
        await db
            .Database
            .ExecuteSqlRawAsync(command, [SingleKey, (int)order], cancellationToken)
            .ConfigureAwait(false);
    }

    internal static ScimProtocolException Mismatch() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "The configured text order differs from the order of the stored sort keys.");

    private static async Task<ScimTextOrder?> ReadAsync(
        IQueryable<ScimTextOrderRecord> rows,
        CancellationToken cancellationToken
    )
    {
        var stored = await rows
            .AsNoTracking()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return stored.Count == 0
            ? null
            : stored[0].TextOrder;
    }
}
