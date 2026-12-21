namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimSetModel
{
    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix
    )
    {
        var entity = builder.RequiredEntity(typeof(ScimSetDelivery), fromDataAnnotation: true);
        entity.ToTable(prefix + "ScimSecurityEventDeliveries", fromDataAnnotation: true);
        ScimTelemetry.ConfigureTraceParent(entity, typeof(ScimSetDelivery));
        entity
            .RequiredProperty(typeof(ScimSetDelivery).GetStorageProperty(nameof(ScimSetDelivery.HistoryRemoved)))
            .HasDefaultValue(false, fromDataAnnotation: true);

        foreach (var name in new[]
            {
                nameof(ScimSetDelivery.Key),
                nameof(ScimSetDelivery.Feed),
                nameof(ScimSetDelivery.Digest),
                nameof(ScimSetDelivery.Installation),
                nameof(ScimSetDelivery.Receiver),
                nameof(ScimSetDelivery.Lease),
                nameof(ScimSetDelivery.DisclosureKey),
                nameof(ScimSetDelivery.DependencyKey),
                nameof(ScimSetDelivery.CreationProof),
            })
        {
            var field = entity.RequiredProperty(
                typeof(ScimSetDelivery).GetStorageProperty(name),
                fromDataAnnotation: true);

            field.HasMaxLength(64);
            field.IsUnicode(false);
            if (name == nameof(ScimSetDelivery.Key))
            {
                field.ValueGenerated(ValueGenerated.Never);
            }
        }

        entity.PrimaryKey([nameof(ScimSetDelivery.Key)], fromDataAnnotation: true);
        entity.HasIndex(
            [nameof(ScimSetDelivery.Feed), nameof(ScimSetDelivery.Acknowledged), nameof(ScimSetDelivery.Created)]);

        entity.HasIndex([nameof(ScimSetDelivery.Acknowledged)]);
        entity.HasIndex([nameof(ScimSetDelivery.Feed), nameof(ScimSetDelivery.Processed)]);
        entity.HasIndex([nameof(ScimSetDelivery.Releasable)]);
        entity.HasIndex([nameof(ScimSetDelivery.Installation), nameof(ScimSetDelivery.Lease)]);
        entity.HasIndex(
            [nameof(ScimSetDelivery.Installation), nameof(ScimSetDelivery.Receiver), nameof(ScimSetDelivery.Lease)]);

        entity.HasIndex([nameof(ScimSetDelivery.Feed), nameof(ScimSetDelivery.NextAttempt)]);
        entity.HasIndex([nameof(ScimSetDelivery.Feed), nameof(ScimSetDelivery.DispatchOrder)]);
        entity.HasIndex([nameof(ScimSetDelivery.CreationProof)]);
        entity.HasIndex(
            [nameof(ScimSetDelivery.Feed), nameof(ScimSetDelivery.DisclosureKey), nameof(ScimSetDelivery.Created)]);

        var receipt = builder.RequiredEntity(typeof(ScimLifecycleReceipt), fromDataAnnotation: true);
        receipt.ToTable(prefix + "ScimLifecycleReceipts", fromDataAnnotation: true);
        foreach (var name in new[]
            {
                nameof(ScimLifecycleReceipt.Key),
                nameof(ScimLifecycleReceipt.Stream),
                nameof(ScimLifecycleReceipt.Fingerprint),
                nameof(ScimLifecycleReceipt.Jti),
            })
        {
            var field = receipt.RequiredProperty(
                typeof(ScimLifecycleReceipt).GetStorageProperty(name),
                fromDataAnnotation: true);

            field.HasMaxLength(64);
            field.IsUnicode(false);
            field.IsRequired(true);
        }

        receipt.Property(
            typeof(ScimLifecycleReceipt).GetStorageProperty(nameof(ScimLifecycleReceipt.Sequence)),
            fromDataAnnotation: true);

        receipt.PrimaryKey([nameof(ScimLifecycleReceipt.Key)], fromDataAnnotation: true);
        receipt
            .RequiredIndex(
                [nameof(ScimLifecycleReceipt.Stream), nameof(ScimLifecycleReceipt.Sequence)],
                fromDataAnnotation: true)
            .IsUnique(true, fromDataAnnotation: true);

        var deletion = builder.RequiredEntity(typeof(ScimSetDeletion), fromDataAnnotation: true);
        deletion.ToTable(prefix + "ScimSecurityEventDeletions", fromDataAnnotation: true);
        var deletionKey = deletion.RequiredProperty(
            typeof(ScimSetDeletion).GetStorageProperty(nameof(ScimSetDeletion.Key)),
            fromDataAnnotation: true);

        deletionKey.HasMaxLength(64);
        deletionKey.IsUnicode(false);
        deletionKey.ValueGenerated(ValueGenerated.Never);
        deletion
            .RequiredProperty(typeof(ScimSetDeletion).GetStorageProperty(nameof(ScimSetDeletion.Deleted)))
            .HasDefaultValue(false, fromDataAnnotation: true);

        deletion.PrimaryKey([nameof(ScimSetDeletion.Key)], fromDataAnnotation: true);

        var dependency = builder.RequiredEntity(typeof(ScimSetDependency), fromDataAnnotation: true);
        dependency.ToTable(prefix + "ScimSecurityEventPrerequisites", fromDataAnnotation: true);
        foreach (var name in new[]
            {
                nameof(ScimSetDependency.Dependent),
                nameof(ScimSetDependency.Required),
                nameof(ScimSetDependency.Evidence),
            })
        {
            var field = dependency.RequiredProperty(
                typeof(ScimSetDependency).GetStorageProperty(name),
                fromDataAnnotation: true);

            field.HasMaxLength(64);
            field.IsUnicode(false);
        }

        dependency.PrimaryKey(
            [nameof(ScimSetDependency.Dependent), nameof(ScimSetDependency.Required)],
            fromDataAnnotation: true);
    }
}
