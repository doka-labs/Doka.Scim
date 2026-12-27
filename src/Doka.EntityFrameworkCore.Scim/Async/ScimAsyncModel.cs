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

        // WHY: The first three columns give the order of a scan. The due time only lets the index sort out waiting
        // operations; reading their rows, which hold the whole request, makes a scan slow while many of them wait.
        entity.HasIndex(
        [
            nameof(ScimAsyncOperation.Revision), nameof(ScimAsyncOperation.Accepted),
            nameof(ScimAsyncOperation.TransactionId), nameof(ScimAsyncOperation.NextAttempt),
        ]);

        entity.HasIndex([nameof(ScimAsyncOperation.SensitiveDeadline)]);
        entity
            .RequiredProperty(typeof(ScimAsyncOperation).GetStorageProperty(nameof(ScimAsyncOperation.Directory)))
            .HasMaxLength(32);

        entity.HasIndex([nameof(ScimAsyncOperation.Directory), nameof(ScimAsyncOperation.OriginalIndex)]);

        // WHY: Each scan asks for every waiting Bulk part whether an earlier part of its request is still open. Without
        // this index that question reads all parts of the request, so the scan grows with the square of its size.
        entity.HasIndex(
        [
            nameof(ScimAsyncOperation.Directory), nameof(ScimAsyncOperation.Revision),
            nameof(ScimAsyncOperation.ExecutionOrder),
        ]);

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
