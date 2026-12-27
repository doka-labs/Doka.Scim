namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimDeviceCredentialModel
{
    private const string TransferTableSuffix = "ScimFdoTransfers";
    private const string TableSuffix = "ScimDeviceCredentials";

    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix,
        IConventionEntityTypeBuilder resource
    )
    {
        var transfer = builder.RequiredEntity(typeof(ScimFdoTransferRecord), fromDataAnnotation: true);
        transfer.ToTable(prefix + TransferTableSuffix, fromDataAnnotation: true);
        var transferKey = transfer.RequiredProperty(
            typeof(ScimFdoTransferRecord).GetStorageProperty(nameof(ScimFdoTransferRecord.OperationId)));

        transferKey.HasMaxLength(36);
        transferKey.IsUnicode(false);
        transferKey.ValueGenerated(ValueGenerated.Never);
        ((IMutableProperty)transferKey.Metadata).IsNullable = false;
        ((IMutableEntityType)transfer.Metadata).SetPrimaryKey([(IMutableProperty)transferKey.Metadata]);
        transfer
            .RequiredProperty(typeof(ScimFdoTransferRecord).GetStorageProperty(nameof(ScimFdoTransferRecord.Revision)))
            .IsConcurrencyToken(true);

        var pipeline = transfer.RequiredProperty(
            typeof(ScimFdoTransferRecord).GetStorageProperty(nameof(ScimFdoTransferRecord.Pipeline)));

        pipeline.HasMaxLength(64);
        pipeline.IsUnicode(false);
        transfer.HasIndex([nameof(ScimFdoTransferRecord.Pipeline), nameof(ScimFdoTransferRecord.ExpiresTicks)]);
        transfer.HasIndex([nameof(ScimFdoTransferRecord.Pipeline), nameof(ScimFdoTransferRecord.EndedTicks)]);
        var entity = builder.RequiredEntity(typeof(ScimDeviceCredentialRecord), fromDataAnnotation: true);
        entity.ToTable(prefix + TableSuffix, fromDataAnnotation: true);
        var metadata = (IMutableEntityType)entity.Metadata;
        foreach (var name in new[]
            {
                nameof(ScimDeviceCredentialRecord.CredentialKey), nameof(ScimDeviceCredentialRecord.StorageKey),
            })
        {
            var key = entity.RequiredProperty(typeof(ScimDeviceCredentialRecord).GetStorageProperty(name));
            key.HasMaxLength(64);
            key.IsUnicode(false);
            key.IsFixedLength(true);
            key.ValueGenerated(ValueGenerated.Never);
            ((IMutableProperty)key.Metadata).IsNullable = false;
        }

        metadata.SetPrimaryKey([metadata.GetProperty(nameof(ScimDeviceCredentialRecord.CredentialKey))]);
        var owner = (IMutableEntityType)resource.Metadata;
        metadata.AddForeignKey(
                [metadata.GetProperty(nameof(ScimDeviceCredentialRecord.StorageKey))],
                owner.RequiredPrimaryKey(),
                owner)
            .DeleteBehavior = DeleteBehavior.Restrict;
    }

    internal static void Validate(
        IReadOnlyModel model,
        string prefix
    )
    {
        var transfer = model.FindEntityType(typeof(ScimFdoTransferRecord));
        if (transfer?.GetScimTableName() != prefix + TransferTableSuffix
            || transfer.FindProperty(nameof(ScimFdoTransferRecord.Revision))
                ?.IsConcurrencyToken
            != true)
        {
            throw new InvalidOperationException("The SCIM FDO transfer model is incomplete.");
        }

        var entity = model.FindEntityType(typeof(ScimDeviceCredentialRecord));
        if (entity?.GetScimTableName() != prefix + TableSuffix
            || entity.FindPrimaryKey()
                ?.Properties is not [{ Name: nameof(ScimDeviceCredentialRecord.CredentialKey) }]
            || !entity
                .GetForeignKeys()
                .Any(key => key.PrincipalEntityType.ClrType == typeof(ScimResourceRecord)
                    && key is
                    {
                        DeleteBehavior: DeleteBehavior.Restrict,
                        Properties: [{ Name: nameof(ScimDeviceCredentialRecord.StorageKey) }],
                    }))
        {
            throw new InvalidOperationException("The SCIM device credential model is incomplete.");
        }
    }
}
