namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimDeliveryModel
{
    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix
    )
    {
        Register<ScimManagedProjectionReceipt>("ScimManagedProjectionReceipts");
        var policy = Register<ScimDeliveryPolicyRow>("ScimDeliveryPolicies");
        policy
            .RequiredProperty(typeof(ScimDeliveryPolicyRow).GetStorageProperty(nameof(ScimDeliveryPolicyRow.Revision)))
            .IsConcurrencyToken(true);

        policy
            .RequiredProperty(
                typeof(ScimDeliveryPolicyRow).GetStorageProperty(nameof(ScimDeliveryPolicyRow.Generation)))
            .IsConcurrencyToken(true);

        var recovery = Register<ScimRecoveryRecord>("ScimDeliveryRecoveries");
        KeyColumn(recovery, nameof(ScimRecoveryRecord.Pipeline));
        KeyColumn(recovery, nameof(ScimRecoveryRecord.Stream));
        recovery.HasIndex([nameof(ScimRecoveryRecord.Stream)]);
        recovery.HasIndex(
            [nameof(ScimRecoveryRecord.Pipeline), nameof(ScimRecoveryRecord.Pending), nameof(ScimRecoveryRecord.Due)]);

        // WHY: Most recoveries of a pipeline are finished. This index gives the maintenance the open ones and the
        // cleanup the expired ones without a read of the whole history.
        recovery.HasIndex([nameof(ScimRecoveryRecord.Pipeline), nameof(ScimRecoveryRecord.Finished)]);

        recovery
            .RequiredProperty(typeof(ScimRecoveryRecord).GetStorageProperty(nameof(ScimRecoveryRecord.Version)))
            .IsConcurrencyToken(true);

        var notice = Register<ScimNoticeRecord>("ScimDeliveryNotices");
        KeyColumn(notice, nameof(ScimNoticeRecord.Pipeline));
        KeyColumn(notice, nameof(ScimNoticeRecord.Recovery));
        notice.HasIndex([nameof(ScimNoticeRecord.Recovery)]);
        notice.HasIndex(
            [nameof(ScimNoticeRecord.Pipeline), nameof(ScimNoticeRecord.Accepted), nameof(ScimNoticeRecord.Due)]);

        notice
            .RequiredProperty(typeof(ScimNoticeRecord).GetStorageProperty(nameof(ScimNoticeRecord.Version)))
            .IsConcurrencyToken(true);

        var stream = Register<ScimDeliveryStreamRecord>("ScimDeliveryStreams");
        stream
            .RequiredProperty(
                typeof(ScimDeliveryStreamRecord).GetStorageProperty(nameof(ScimDeliveryStreamRecord.LastSequence)))
            .IsConcurrencyToken(true);

        var message = Register<ScimDeliveryMessage>("ScimDeliveryMessages");
        ScimTelemetry.ConfigureTraceParent(message, typeof(ScimDeliveryMessage));
        KeyColumn(message, nameof(ScimDeliveryMessage.Destination));
        KeyColumn(message, nameof(ScimDeliveryMessage.Stream));
        KeyColumn(message, nameof(ScimDeliveryMessage.CollectionKey));
        KeyColumn(message, nameof(ScimDeliveryMessage.Pipeline));
        KeyColumn(message, nameof(ScimDeliveryMessage.OperationId));
        KeyColumn(message, nameof(ScimDeliveryMessage.RecoveryId));
        message.HasIndex([nameof(ScimDeliveryMessage.OperationId)]);
        message.HasIndex([nameof(ScimDeliveryMessage.RecoveryId)]);
        message.HasIndex(
            [nameof(ScimDeliveryMessage.Pipeline), nameof(ScimDeliveryMessage.State), nameof(ScimDeliveryMessage.Due)]);

        // WHY: Stored values and records have different retentions, so the cleanup looks for each of them up to its own
        // cutoff. Without the payload column it reads every completed message in every pass.
        message.HasIndex(
        [
            nameof(ScimDeliveryMessage.Pipeline), nameof(ScimDeliveryMessage.State),
            nameof(ScimDeliveryMessage.PayloadState), nameof(ScimDeliveryMessage.Finished),
        ]);

        message.HasIndex(
        [
            nameof(ScimDeliveryMessage.Destination), nameof(ScimDeliveryMessage.State), nameof(ScimDeliveryMessage.Due),
        ]);

        message
            .RequiredIndex([nameof(ScimDeliveryMessage.Stream), nameof(ScimDeliveryMessage.Sequence)])
            .IsUnique(true);

        message
            .RequiredProperty(typeof(ScimDeliveryMessage).GetStorageProperty(nameof(ScimDeliveryMessage.Version)))
            .IsConcurrencyToken(true);

        var transition = Register<ScimDeliveryTransitionRecord>("ScimDeliveryTransitions");
        KeyColumn(transition, nameof(ScimDeliveryTransitionRecord.Message));
        transition
            .RequiredIndex([nameof(ScimDeliveryTransitionRecord.Message), nameof(ScimDeliveryTransitionRecord.Number)])
            .IsUnique(true);

        var dependency = Register<ScimDeliveryDependency>("ScimDeliveryDependencies");
        KeyColumn(dependency, nameof(ScimDeliveryDependency.Message));
        KeyColumn(dependency, nameof(ScimDeliveryDependency.Requires));
        dependency
            .RequiredIndex([nameof(ScimDeliveryDependency.Message), nameof(ScimDeliveryDependency.Requires)])
            .IsUnique(true);

        dependency.HasIndex([nameof(ScimDeliveryDependency.Requires)]);

        IConventionEntityTypeBuilder Register<T>(
            string table
        )
        {
            var entity = builder.RequiredEntity(typeof(T), fromDataAnnotation: true);
            entity.ToTable(prefix + table);
            var id = KeyColumn(entity, "Id");
            id.ValueGenerated(ValueGenerated.Never);
            entity.PrimaryKey([id.Metadata]);

            return entity;
        }
    }

    private static IConventionPropertyBuilder KeyColumn(
        IConventionEntityTypeBuilder entity,
        string name
    )
    {
        var property = entity.RequiredProperty(entity.Metadata.ClrType.GetStorageProperty(name));
        property.HasMaxLength(64);
        property.IsUnicode(false);

        return property;
    }

    internal static void Validate(
        IReadOnlyModel model,
        string prefix
    )
    {
        if (model
                .FindEntityType(typeof(ScimManagedProjectionReceipt))
                ?.GetScimTableName()
            != prefix + "ScimManagedProjectionReceipts"
            || model
                .FindEntityType(typeof(ScimDeliveryPolicyRow))
                ?.GetScimTableName()
            != prefix + "ScimDeliveryPolicies"
            || model
                .FindEntityType(typeof(ScimRecoveryRecord))
                ?.GetScimTableName()
            != prefix + "ScimDeliveryRecoveries"
            || model
                .FindEntityType(typeof(ScimNoticeRecord))
                ?.GetScimTableName()
            != prefix + "ScimDeliveryNotices"
            || model
                .FindEntityType(typeof(ScimDeliveryMessage))
                ?.GetScimTableName()
            != prefix + "ScimDeliveryMessages"
            || model
                .FindEntityType(typeof(ScimDeliveryTransitionRecord))
                ?.GetScimTableName()
            != prefix + "ScimDeliveryTransitions"
            || model
                .FindEntityType(typeof(ScimDeliveryStreamRecord))
                ?.GetScimTableName()
            != prefix + "ScimDeliveryStreams"
            || model
                .FindEntityType(typeof(ScimDeliveryDependency))
                ?.GetScimTableName()
            != prefix + "ScimDeliveryDependencies")
        {
            throw new InvalidOperationException("The SCIM target delivery model is incomplete.");
        }
    }
}
