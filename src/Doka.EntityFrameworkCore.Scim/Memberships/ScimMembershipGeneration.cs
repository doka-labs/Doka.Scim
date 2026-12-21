namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimMembershipGeneration.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimMembershipGeneration : IScimStorageMetadata
{
    internal ScimMembershipGeneration(
        string inventoryDigest
    )
    {
        InventoryDigest = inventoryDigest;
    }

    internal string InventoryDigest { get; init; }
    internal long Revision { get; set; }

    internal static async Task LockAsync(
        DbContext db,
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        var entity = db.Model.RequiredEntityType(typeof(ScimMembershipGeneration));
        var table = StoreObjectIdentifier.Table(entity.RequiredTableName(), entity.GetSchema());
        var sql = db.GetService<ISqlGenerationHelper>();
        var target = sql.DelimitIdentifier(table.Name, table.Schema);

        string Column(
            string property
        ) => sql.DelimitIdentifier(
            entity
                .GetProperty(property)
                .RequiredColumnName(table));

        var key = Column(nameof(InventoryDigest));
        var revision = Column(nameof(Revision));

        // WHY: Different group rows can change the same derived user revision. The topology generation is shared by
        // those writers.
        var insert = $"INSERT INTO {target} ({key}, {revision}) VALUES ({{0}}, 0)";
        var command = db.Database.ProviderName switch
        {
            "Doka.EntityFrameworkCore.MySql" => $"{insert} ON DUPLICATE KEY UPDATE {revision} = {revision}",
            "Npgsql.EntityFrameworkCore.PostgreSQL" => $"{insert} ON CONFLICT ({key}) DO UPDATE SET {revision} = "
                + $"{sql.DelimitIdentifier(table.Name)}.{revision}",
            "Microsoft.EntityFrameworkCore.SqlServer" =>
                $"IF NOT EXISTS (SELECT 1 FROM {target} WITH (UPDLOCK, HOLDLOCK) WHERE {key} = {{0}}) {insert}",
            _ => throw new InvalidOperationException("The selected database cannot lock the membership generation."),
        };

        await db
            .Database
            .ExecuteSqlRawAsync(command, [ScimJournalInventory.Key(scope)], cancellationToken)
            .ConfigureAwait(false);
    }
}
