namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimProvisioningModel
{
    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix,
        IConventionEntityTypeBuilder reservation
    )
    {
        var resource = Table<ScimResourceRecord>(builder, prefix + "ScimResources");
        Link(resource, reservation);
        FixedKey(resource, nameof(ScimResourceRecord.InventoryDigest));
        FixedKey(resource, nameof(ScimResourceRecord.ScopeTypeKey));
        FixedKey(resource, nameof(ScimResourceRecord.EndpointKey));
        FixedKey(resource, nameof(ScimResourceRecord.VersionToken));
        FixedKey(resource, nameof(ScimResourceRecord.ExternalKey));
        FixedKey(resource, nameof(ScimResourceRecord.DisplayKey));
        resource
            .RequiredProperty(
                typeof(ScimResourceRecord).GetStorageProperty(nameof(ScimResourceRecord.ManagerDisplayJsonSuffix)))
            .IsUnicode(false);

        resource.HasIndex([nameof(ScimResourceRecord.InventoryDigest), nameof(ScimResourceRecord.VersionToken)]);
        resource.HasIndex([nameof(ScimResourceRecord.ScopeTypeKey), nameof(ScimResourceRecord.EndpointKey)]);
        resource.HasIndex([nameof(ScimResourceRecord.InventoryDigest), nameof(ScimResourceRecord.IdBucket)]);
        resource.HasIndex([nameof(ScimResourceRecord.InventoryDigest), nameof(ScimResourceRecord.DisplayBucket)]);
        resource.HasIndex([nameof(ScimResourceRecord.InventoryDigest), nameof(ScimResourceRecord.ExternalBucket)]);
        resource.HasIndex([nameof(ScimResourceRecord.InventoryDigest), nameof(ScimResourceRecord.CreatedUtcTicks)]);
        resource.HasIndex([nameof(ScimResourceRecord.InventoryDigest), nameof(ScimResourceRecord.ModifiedUtcTicks)]);

        // WHY: A bucket holds only the first eight order bytes, so values with a common prefix share one bucket. An
        // equality filter needs the key of the whole value.
        resource.HasIndex([nameof(ScimResourceRecord.ExternalKey)]);
        resource.HasIndex([nameof(ScimResourceRecord.DisplayKey)]);
        var subjects = builder.RequiredEntity(typeof(ScimSubjectBindingRecord), fromDataAnnotation: true);
        subjects.ToTable(prefix + "ScimMeBindings", fromDataAnnotation: true);
        FixedKey(subjects, nameof(ScimSubjectBindingRecord.SubjectDigest));
        FixedKey(subjects, nameof(ScimSubjectBindingRecord.StorageKey));
        var binding = (IMutableEntityType)subjects.Metadata;
        var owner = (IMutableEntityType)resource.Metadata;
        binding.SetPrimaryKey([binding.GetProperty(nameof(ScimSubjectBindingRecord.SubjectDigest))]);
        binding.AddForeignKey(
                [binding.GetProperty(nameof(ScimSubjectBindingRecord.StorageKey))],
                owner.RequiredPrimaryKey(),
                owner)
            .DeleteBehavior = DeleteBehavior.Cascade;

        subjects.HasIndex([nameof(ScimSubjectBindingRecord.StorageKey)]);
        ScimAttributeModel.Configure(builder, prefix, resource);
        ScimDeviceCredentialModel.Configure(builder, prefix, resource);
        var privateAttributes = Table<ScimPrivateAttributeRecord>(builder, prefix + "ScimPrivateAttributes");
        Link(privateAttributes, resource);
        Link(Table<ScimMemberCarrierRecord>(builder, prefix + "ScimMemberCarriers"), resource);
        ScimChannelModel.Configure(builder, prefix, resource);
        var entra = Table<ScimEntraBindingState>(builder, prefix + "ScimEntraBindings");
        entra
            .RequiredProperty(typeof(ScimEntraBindingState).GetStorageProperty(nameof(ScimEntraBindingState.Revision)))
            .IsConcurrencyToken(true);

        ScimDeviceGrants.Configure(builder, prefix, resource);
        ScimMembershipModel.Configure(builder, prefix, resource);
        resource
            .RequiredProperty(typeof(ScimResourceRecord).GetStorageProperty(nameof(ScimResourceRecord.Revision)))
            .IsConcurrencyToken(true);

        var user = Table<ScimUser>(builder, prefix + "ScimUsers");
        Link(user, resource);
        ScimCredentialModel.Configure(user);
        user.HasIndex([nameof(ScimUser.UserNameBucket)]);
        FixedKey(user, nameof(ScimUser.ScopedNameKey));
        user
            .RequiredIndex([nameof(ScimUser.ScopedNameKey)])
            .IsUnique(true);

        var group = Table<ScimGroup>(builder, prefix + "ScimGroups");
        Link(group, resource);
        var journal = Table<ScimJournalEntry>(builder, prefix + "ScimJournalEntries", journal: true);
        Link(journal, reservation);
        foreach (var name in new[]
            {
                nameof(ScimJournalEntry.ReleasedValues),
                nameof(ScimJournalEntry.MappingLinks),
                nameof(ScimJournalEntry.WriteConfirmation),
            })
        {
            ((IMutableEntityType)journal.Metadata).AddProperty(typeof(ScimJournalEntry).GetStorageProperty(name));
        }

        journal
            .RequiredProperty(typeof(ScimJournalEntry).GetStorageProperty(nameof(ScimJournalEntry.RunId)))
            .HasMaxLength(ScimFileRunHost.MaximumRunIdLength);

        ScimJournalInventory.Configure(builder, prefix, journal);
    }

    internal static void Validate(
        IReadOnlyModel model,
        string prefix
    )
    {
        var resource = CheckTable<ScimResourceRecord>(model, prefix + "ScimResources");
        CheckLink(resource, typeof(ScimIdentityReservation));
        if (resource.FindProperty(nameof(ScimResourceRecord.Revision))
                ?.IsConcurrencyToken
            != true)
        {
            throw new InvalidOperationException("The SCIM resource revision concurrency token is missing.");
        }

        if (resource.FindProperty(nameof(ScimResourceRecord.ManagerDisplayJsonSuffix)) is not { IsNullable: true })
        {
            throw new InvalidOperationException("The SCIM manager display validator column is missing.");
        }

        var subjects = CheckTable<ScimSubjectBindingRecord>(model, prefix + "ScimMeBindings");
        if (subjects.FindPrimaryKey()
                ?.Properties is not [{ Name: nameof(ScimSubjectBindingRecord.SubjectDigest) }]
            || !subjects
                .GetForeignKeys()
                .Any(fk => fk.PrincipalEntityType.ClrType == typeof(ScimResourceRecord)
                    && fk is
                    {
                        Properties: [{ Name: nameof(ScimSubjectBindingRecord.StorageKey) }],
                        DeleteBehavior: DeleteBehavior.Cascade,
                    }))
        {
            throw new InvalidOperationException(
                "The /Me subject binding model requires a unique claim and cascading resource ownership.");
        }

        ScimAttributeModel.Validate(model, prefix);
        if (!CheckTable<ScimEntraBindingState>(model, prefix + "ScimEntraBindings")
            .GetProperty(nameof(ScimEntraBindingState.Revision))
            .IsConcurrencyToken)
        {
            throw new InvalidOperationException("The compatibility revision requires concurrency protection.");
        }

        ScimDeviceCredentialModel.Validate(model, prefix);
        ScimDeviceGrants.Validate(model, prefix);
        CheckLink(
            CheckTable<ScimPrivateAttributeRecord>(model, prefix + "ScimPrivateAttributes"),
            typeof(ScimResourceRecord));

        CheckLink(
            CheckTable<ScimMemberCarrierRecord>(model, prefix + "ScimMemberCarriers"),
            typeof(ScimResourceRecord));

        ScimChannelModel.Validate(model, prefix);
        ScimMembershipModel.Validate(model, prefix);
        var user = CheckTable<ScimUser>(model, prefix + "ScimUsers");
        CheckLink(user, typeof(ScimResourceRecord));
        ScimCredentialModel.Validate(model);
        CheckLink(CheckTable<ScimGroup>(model, prefix + "ScimGroups"), typeof(ScimResourceRecord));
        var journal = CheckTable<ScimJournalEntry>(model, prefix + "ScimJournalEntries");
        CheckLink(journal, typeof(ScimIdentityReservation), journal: true);
        CheckTable<ScimJournalInventory>(model, prefix + "ScimJournalInventories");
        if (!user
            .GetIndexes()
            .Any(index => index is { IsUnique: true, Properties: [{ Name: nameof(ScimUser.ScopedNameKey) }] }))
        {
            throw new InvalidOperationException("The SCIM user name uniqueness constraint is missing.");
        }
    }

    private static void CheckLink(
        IReadOnlyEntityType entity,
        Type principal,
        bool journal = false
    )
    {
        var key = entity.RequiredPrimaryKey()
            .Properties;

        if (!(journal
                ? key is [{ Name: nameof(ScimUser.StorageKey) }, { Name: nameof(ScimJournalEntry.Revision) }]
                : key is [{ Name: nameof(ScimUser.StorageKey) }])
            || !entity
                .GetForeignKeys()
                .Any(fk => fk.PrincipalEntityType.ClrType == principal
                    && fk.PrincipalKey == fk.PrincipalEntityType.FindPrimaryKey()
                    && fk is
                    {
                        Properties: [{ Name: nameof(ScimUser.StorageKey) }],
                        DeleteBehavior: DeleteBehavior.Restrict,
                    }))
        {
            throw new InvalidOperationException("The SCIM identity relationship is missing or incompatible.");
        }
    }

    private static IReadOnlyEntityType CheckTable<T>(
        IReadOnlyModel model,
        string table
    )
    {
        var entity = model.FindEntityType(typeof(T));
        if (entity?.GetScimTableName() != table
            || entity.FindPrimaryKey() is null)
        {
            throw new InvalidOperationException(
                "The SCIM provisioning model is incomplete or bound to another prefix.");
        }

        return entity;
    }

    private static IConventionEntityTypeBuilder Table<T>(
        IConventionModelBuilder model,
        string table,
        bool journal = false
    )
    {
        var entity = model.Entity(typeof(T), fromDataAnnotation: true)
            ?? throw new InvalidOperationException("A SCIM store entity could not be registered.");

        entity.ToTable(table, fromDataAnnotation: true);
        FixedKey(entity, nameof(ScimUser.StorageKey));
        string[] columns = journal
            ? [nameof(ScimUser.StorageKey), nameof(ScimJournalEntry.Revision)]
            : [nameof(ScimUser.StorageKey)];

        var mutable = (IMutableEntityType)entity.Metadata;
        foreach (var column in columns)
        {
            var property = entity.RequiredProperty(typeof(T).GetStorageProperty(column));
            ((IMutableProperty)property.Metadata).IsNullable = false;
        }

        mutable.SetPrimaryKey(
            columns
                .Select(mutable.GetProperty)
                .ToArray());

        return entity;
    }

    private static void FixedKey(
        IConventionEntityTypeBuilder entity,
        string name
    )
    {
        var property = entity.RequiredProperty(entity.Metadata.ClrType.GetStorageProperty(name));
        property.HasMaxLength(64);
        property.IsUnicode(false);
        property.IsFixedLength(true);
        property.ValueGenerated(ValueGenerated.Never);
    }

    private static void Link(
        IConventionEntityTypeBuilder dependent,
        IConventionEntityTypeBuilder principal
    )
    {
        var foreign = (IMutableEntityType)dependent.Metadata;
        var target = (IMutableEntityType)principal.Metadata;
        foreign.AddForeignKey([foreign.GetProperty(nameof(ScimUser.StorageKey))], target.RequiredPrimaryKey(), target)
            .DeleteBehavior = DeleteBehavior.Restrict;
    }
}
