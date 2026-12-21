namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimAsyncModel
{
    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix
    )
    {
        var entity = builder.Entity(typeof(ScimAsyncOperation), fromDataAnnotation: true)
            ?? throw new InvalidOperationException("The asynchronous operation mapping is unavailable.");

        entity.ToTable(prefix + "ScimAsyncOperations", fromDataAnnotation: true);
        ScimTelemetry.ConfigureTraceParent(entity, typeof(ScimAsyncOperation));
        var key = entity.RequiredProperty(
            typeof(ScimAsyncOperation).GetStorageProperty(nameof(ScimAsyncOperation.TransactionId)));

        key.HasMaxLength(48);
        key.IsUnicode(false);
        key.ValueGenerated(ValueGenerated.Never);
        var collectionKey = entity.RequiredProperty(
            typeof(ScimAsyncOperation).GetStorageProperty(nameof(ScimAsyncOperation.CollectionKey)));

        collectionKey.HasMaxLength(64);
        collectionKey.IsUnicode(false);
        entity.PrimaryKey([nameof(ScimAsyncOperation.TransactionId)], fromDataAnnotation: true);
        entity
            .RequiredProperty(typeof(ScimAsyncOperation).GetStorageProperty(nameof(ScimAsyncOperation.Revision)))
            .IsConcurrencyToken(true);

        entity.HasIndex(
        [
            nameof(ScimAsyncOperation.Revision), nameof(ScimAsyncOperation.Accepted),
            nameof(ScimAsyncOperation.TransactionId),
        ]);

        entity.HasIndex([nameof(ScimAsyncOperation.SensitiveDeadline)]);
        entity
            .RequiredProperty(typeof(ScimAsyncOperation).GetStorageProperty(nameof(ScimAsyncOperation.Directory)))
            .HasMaxLength(32);

        entity.HasIndex([nameof(ScimAsyncOperation.Directory), nameof(ScimAsyncOperation.OriginalIndex)]);
        entity.HasIndex([nameof(ScimAsyncOperation.Revision), nameof(ScimAsyncOperation.Completed)]);
    }

    internal static void Validate(
        IReadOnlyModel model,
        string prefix
    )
    {
        var entity = model.FindEntityType(typeof(ScimAsyncOperation));
        if (entity?.GetScimTableName() != prefix + "ScimAsyncOperations"
            || entity.FindPrimaryKey()
                ?.Properties is not [{ Name: nameof(ScimAsyncOperation.TransactionId) }]
            || entity.FindProperty(nameof(ScimAsyncOperation.Revision))
                ?.IsConcurrencyToken
            != true)
        {
            throw new InvalidOperationException("The asynchronous operation mapping is incomplete.");
        }
    }
}
