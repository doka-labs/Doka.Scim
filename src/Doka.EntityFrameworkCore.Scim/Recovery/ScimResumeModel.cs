namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimResumeModel
{
    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix
    )
    {
        var operation = Table<ScimResumeOperation>("ScimResumeOperations");
        var part = Table<ScimResumePart>("ScimResumeTargets");
        var transition = Table<ScimResumeTransition>("ScimResumeChanges");
        Link(part, operation, nameof(ScimResumePart.Operation));
        Link(transition, part, nameof(ScimResumeTransition.Part));
        transition.Property(typeof(ScimResumeTransition).GetStorageProperty(nameof(ScimResumeTransition.Revision)));
        transition
            .RequiredIndex([nameof(ScimResumeTransition.Part), nameof(ScimResumeTransition.Revision)])
            .IsUnique(true);

        part.HasIndex([nameof(ScimResumePart.Operation)]);
        part
            .RequiredProperty(typeof(ScimResumePart).GetStorageProperty(nameof(ScimResumePart.Revision)))
            .IsConcurrencyToken(true);

        static void Link(
            IConventionEntityTypeBuilder child,
            IConventionEntityTypeBuilder parent,
            string name
        )
        {
            var owner = (IMutableProperty)child.RequiredProperty(child.Metadata.ClrType.GetStorageProperty(name))
                .Metadata;

            owner.SetMaxLength(64);
            owner.SetIsUnicode(false);
            owner.IsNullable = false;
            var target = (IMutableEntityType)parent.Metadata;
            ((IMutableEntityType)child.Metadata).AddForeignKey(owner, target.RequiredPrimaryKey(), target)
                .DeleteBehavior = DeleteBehavior.Restrict;
        }

        IConventionEntityTypeBuilder Table<T>(
            string suffix
        )
        {
            var entity = builder.RequiredEntity(typeof(T), fromDataAnnotation: true);
            entity.ToTable(prefix + suffix, fromDataAnnotation: true);
            var id = (IMutableProperty)entity.RequiredProperty(typeof(T).GetStorageProperty("Id"))
                .Metadata;

            id.SetMaxLength(64);
            id.SetIsUnicode(false);
            id.IsNullable = false;
            ((IMutableEntityType)entity.Metadata).SetPrimaryKey(id);

            return entity;
        }
    }

    internal static void Validate(
        IReadOnlyModel model,
        string prefix
    )
    {
        if (model
                .FindEntityType(typeof(ScimResumeOperation))
                ?.GetScimTableName()
            != prefix + "ScimResumeOperations"
            || model
                .FindEntityType(typeof(ScimResumePart))
                ?.GetScimTableName()
            != prefix + "ScimResumeTargets"
            || model
                .FindEntityType(typeof(ScimResumeTransition))
                ?.GetScimTableName()
            != prefix + "ScimResumeChanges")
        {
            throw new InvalidOperationException("The SCIM administrative recovery model is incomplete.");
        }
    }
}
