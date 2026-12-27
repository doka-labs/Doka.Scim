namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimCoordinationLock.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimCoordinationLock : IScimStorageMetadata
{
    internal ScimCoordinationLock() { }

    internal string Key { get; set; } = string.Empty;

    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix
    )
    {
        var entity = builder.Entity(typeof(ScimCoordinationLock), fromDataAnnotation: true)
            ?? throw new InvalidOperationException("The SCIM coordination mapping is unavailable.");

        entity.ToTable(prefix + "ScimCoordinationLocks", fromDataAnnotation: true);
        var key = entity.RequiredProperty(typeof(ScimCoordinationLock).GetStorageProperty(nameof(Key)));
        key.HasMaxLength(64);
        key.IsUnicode(false);
        key.IsFixedLength(true);
        key.ValueGenerated(ValueGenerated.Never);
        entity.PrimaryKey([nameof(Key)], fromDataAnnotation: true);
    }

    /// <summary>Locks the rows of the keys exclusively in ordinal order on an engine with locking reads.</summary>
    /// <remarks>
    /// A limit counted over rows that several units can add needs one row all of them lock: a count under repeatable
    /// read reads a snapshot, and its gap locks do not exclude each other. The upsert creates the row on first use and
    /// takes its record lock either way. Under repeatable read it must run before the first ordinary read of the unit,
    /// or the engine ends it as a serialization failure once another unit changed the row. Other engines run
    /// serializable transactions, which already order the counting units.
    /// </remarks>
    internal static async Task LockAsync(
        DbContext db,
        IEnumerable<string> keys,
        CancellationToken cancellationToken
    )
    {
        if (!ScimRowLocking.LocksRows(db))
        {
            return;
        }

        var entity = db.Model.RequiredEntityType(typeof(ScimCoordinationLock));
        var table = StoreObjectIdentifier.Table(entity.RequiredTableName(), entity.GetSchema());
        var sql = db.GetService<ISqlGenerationHelper>();
        var target = sql.DelimitIdentifier(table.Name, table.Schema);
        var column = sql.DelimitIdentifier(
            entity
                .GetProperty(nameof(Key))
                .RequiredColumnName(table));

        var ordered = keys
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray<object>();

        if (ordered.Length == 0)
        {
            return;
        }

        // WHY: One statement locks the rows in the order of its values, so a write with many keys needs one round trip.
        var values = string.Join(", ", ordered.Select((_, index) => $"({{{index}}})"));
        var command = $"INSERT INTO {target} ({column}) VALUES {values} ON DUPLICATE KEY UPDATE {column} = {column}";
        await db
            .Database
            .ExecuteSqlRawAsync(command, ordered, cancellationToken)
            .ConfigureAwait(false);
    }
}
