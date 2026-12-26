namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimAccountModel
{
    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix
    )
    {
        var account = Table<ScimAccountRecord>("ScimAccounts");
        var link = Table<ScimAccountLink>("ScimAccountLinks");
        var rights = Table<ScimAccountRight>("ScimAccountRights");
        var history = Table<ScimAccountEvent>("ScimAccountEvents");
        var profile = Table<ScimManagedProfileField>("ScimManagedProfileFields");
        Column(profile, nameof(ScimManagedProfileField.PolicyFingerprint), true);
        Column(account, nameof(ScimAccountRecord.PolicyFingerprint), true);
        Column(link, nameof(ScimAccountLink.PolicyFingerprint), true);
        AddForeignKey(profile, account, "AccountId", true);
        profile
            .RequiredProperty(typeof(ScimManagedProfileField).GetStorageProperty("Revision"))
            .IsConcurrencyToken(true);

        AddForeignKey(link, account, "AccountId", false);
        AddForeignKey(rights, link, "LinkId", true);
        AddForeignKey(rights, account, "AccountId", true);
        AddForeignKey(history, account, "AccountId", true);
        Column(account, nameof(ScimAccountRecord.TargetScopeKey), true);
        account.RequiredProperty(typeof(ScimAccountRecord).GetStorageProperty(nameof(ScimAccountRecord.Generation)));
        account.HasIndex(
        [
            nameof(ScimAccountRecord.TargetScopeKey), nameof(ScimAccountRecord.Generation),
            nameof(ScimAccountRecord.Id),
        ]);

        account.RequiredProperty(
            typeof(ScimAccountRecord).GetStorageProperty(nameof(ScimAccountRecord.OverrideExpires)));

        account.HasIndex(
        [
            nameof(ScimAccountRecord.TargetScopeKey), nameof(ScimAccountRecord.OverrideExpires),
            nameof(ScimAccountRecord.Id),
        ]);

        Index(link, "SubjectKey");
        Index(history, "OperationId");
        history.RequiredProperty(typeof(ScimAccountEvent).GetStorageProperty(nameof(ScimAccountEvent.UtcTicks)));
        history.HasIndex([nameof(ScimAccountEvent.UtcTicks)]);
        link.RequiredProperty(typeof(ScimAccountLink).GetStorageProperty(nameof(ScimAccountLink.EndedUtcTicks)));
        link.HasIndex([nameof(ScimAccountLink.EndedUtcTicks)]);
        profile.RequiredProperty(
            typeof(ScimManagedProfileField).GetStorageProperty(nameof(ScimManagedProfileField.ReleasedUtcTicks)));

        profile.HasIndex([nameof(ScimManagedProfileField.ReleasedUtcTicks)]);
        account
            .RequiredProperty(typeof(ScimAccountRecord).GetStorageProperty("Revision"))
            .IsConcurrencyToken(true);

        link
            .RequiredProperty(typeof(ScimAccountLink).GetStorageProperty("Revision"))
            .IsConcurrencyToken(true);

        IConventionEntityTypeBuilder Table<T>(
            string suffix
        )
        {
            var entity = builder.RequiredEntity(typeof(T), true);
            entity.ToTable(prefix + suffix, fromDataAnnotation: true);
            var key = Column(entity, "Id", true);
            ((IMutableEntityType)entity.Metadata).SetPrimaryKey(key);

            return entity;
        }
    }

    private static void Index(
        IConventionEntityTypeBuilder entity,
        string name
    )
    {
        Column(entity, name, true);
        entity.HasIndex([name]);
    }

    private static IMutableProperty Column(
        IConventionEntityTypeBuilder entity,
        string name,
        bool required
    )
    {
        var column = entity.RequiredProperty(entity.Metadata.ClrType.GetStorageProperty(name));
        column.HasMaxLength(64);
        column.IsUnicode(false);
        var property = (IMutableProperty)column.Metadata;
        property.IsNullable = !required;

        return property;
    }

    private static void AddForeignKey(
        IConventionEntityTypeBuilder entity,
        IConventionEntityTypeBuilder parent,
        string name,
        bool required
    )
    {
        var column = Column(entity, name, required);
        var target = (IMutableEntityType)parent.Metadata;
        ((IMutableEntityType)entity.Metadata).AddForeignKey(column, target.RequiredPrimaryKey(), target)
            .DeleteBehavior = DeleteBehavior.Restrict;

        entity.HasIndex([name]);
    }

    internal static void Validate(
        IReadOnlyModel model,
        string prefix
    )
    {
        foreach (var (type, suffix) in new[]
            {
                (typeof(ScimAccountRecord), "ScimAccounts"),
                (typeof(ScimAccountLink), "ScimAccountLinks"),
                (typeof(ScimAccountRight), "ScimAccountRights"),
                (typeof(ScimAccountEvent), "ScimAccountEvents"),
                (typeof(ScimManagedProfileField), "ScimManagedProfileFields"),
            })
        {
            if (model
                    .FindEntityType(type)
                    ?.GetScimTableName()
                != prefix + suffix)
            {
                throw new InvalidOperationException("The SCIM account projection model is incomplete.");
            }
        }
    }
}
