namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimJournalInventory.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimJournalInventory : IScimStorageMetadata
{
    internal static readonly TimeSpan DefaultRetention = TimeSpan.FromDays(90);

    internal ScimJournalInventory(
        string id,
        string tenantId,
        string sourceId
    )
    {
        Id = id;
        TenantId = tenantId;
        SourceId = sourceId;
    }

    internal string Id { get; init; }
    internal string TenantId { get; init; }
    internal string SourceId { get; init; }
    internal long RetentionTicks { get; set; } = DefaultRetention.Ticks;
    internal long Revision { get; set; } = 1;
    internal long? LastRemovalTicks { get; set; }
    internal long ExpiredRemoved { get; set; }
    internal long PrivacyRemoved { get; set; }

    internal static string Key(
        ScimProvisioningScope scope
    ) => ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, string.Empty);

    internal static async Task<bool> NeedsBootstrapAsync(
        DbContext db,
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        var key = Key(scope);
        if (!await db
            .Set<ScimJournalInventory>()
            .AnyAsync(row => row.Id == key, cancellationToken)
            .ConfigureAwait(false))
        {
            return true;
        }

        return scope.ServiceBase is not null
            && !await db
                .Set<ScimReferenceSource>()
                .AnyAsync(row => row.InventoryDigest == key, cancellationToken)
                .ConfigureAwait(false);
    }

    internal static async Task LockBootstrapAsync(
        DbContext db,
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        var entity = db.Model.RequiredEntityType(typeof(ScimJournalInventory));
        var table = StoreObjectIdentifier.Table(entity.RequiredTableName(), entity.GetSchema());
        var sql = db.GetService<ISqlGenerationHelper>();

        string Column(
            string property
        ) => sql.DelimitIdentifier(
            entity
                .GetProperty(property)
                .RequiredColumnName(table));

        var target = sql.DelimitIdentifier(table.Name, table.Schema);
        var key = Column(nameof(Id));

        // WHY: Concurrent first writers can hold compatible gap locks on a missing InnoDB row. The bootstrap upsert
        // takes the record lock before either reads.
        var command = $$"""
            INSERT INTO {{target}} (
                {{key}},
                {{Column(nameof(TenantId))}},
                {{Column(nameof(SourceId))}},
                {{Column(nameof(RetentionTicks))}},
                {{Column(nameof(Revision))}},
                {{Column(nameof(ExpiredRemoved))}},
                {{Column(nameof(PrivacyRemoved))}})
            VALUES ({0}, {1}, {2}, {3}, 1, 0, 0)
            ON DUPLICATE KEY UPDATE {{key}} = {{key}}
            """;

        await db
            .Database
            .ExecuteSqlRawAsync(
                command,
                [Key(scope), scope.TenantId, scope.SourceId, DefaultRetention.Ticks],
                cancellationToken)
            .ConfigureAwait(false);
    }

    internal static async Task<ScimJournalInventory> RequireAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
    {
        var key = Key(scope);
        var existing = await db
            .Set<ScimJournalInventory>()
            .SingleOrDefaultAsync(row => row.Id == key, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            if (existing.TenantId != scope.TenantId
                || existing.SourceId != scope.SourceId)
            {
                throw new InvalidOperationException("The journal inventory does not match the authorized source.");
            }

            return existing;
        }

        var created = new ScimJournalInventory(id: key, tenantId: scope.TenantId, sourceId: scope.SourceId);
        session.Approve(db.Add(created));

        return created;
    }

    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix,
        IConventionEntityTypeBuilder journal
    )
    {
        var policy = builder.RequiredEntity(typeof(ScimJournalInventory), fromDataAnnotation: true);
        policy.ToTable(prefix + "ScimJournalInventories", fromDataAnnotation: true);
        var key = policy.RequiredProperty(typeof(ScimJournalInventory).GetStorageProperty(nameof(Id)));
        key.HasMaxLength(64);
        key.IsUnicode(false);
        key.IsFixedLength(true);
        var id = (IMutableProperty)key.Metadata;
        id.IsNullable = false;
        ((IMutableEntityType)policy.Metadata).SetPrimaryKey([id]);
        policy
            .RequiredProperty(typeof(ScimJournalInventory).GetStorageProperty(nameof(Revision)))
            .IsConcurrencyToken(true);

        var digest = journal.RequiredProperty(
            typeof(ScimJournalEntry).GetStorageProperty(nameof(ScimJournalEntry.InventoryDigest)));

        digest.HasMaxLength(64);
        digest.IsUnicode(false);
        digest.IsFixedLength(true);
        journal.HasIndex([nameof(ScimJournalEntry.InventoryDigest), nameof(ScimJournalEntry.ChangedUtcTicks)]);
        journal.HasIndex([nameof(ScimJournalEntry.ChangedUtcTicks), nameof(ScimJournalEntry.InventoryDigest)]);
    }
}
