namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimCursorModel
{
    private const string Suffix = "ScimCursorReferences";

    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix
    )
    {
        var entity = builder.Entity(typeof(ScimCursorReference), fromDataAnnotation: true)
            ?? throw new InvalidOperationException("The SCIM cursor reference mapping cannot be registered.");

        entity.ToTable(prefix + Suffix, fromDataAnnotation: true);
        var type = typeof(ScimCursorReference);
        var key = entity.RequiredProperty(type.GetStorageProperty(nameof(ScimCursorReference.StorageKey)));
        entity.Property(type.GetStorageProperty(nameof(ScimCursorReference.ExpiresUtcTicks)));
        entity
            .RequiredProperty(type.GetStorageProperty(nameof(ScimCursorReference.ProtectedState)))
            .IsRequired(true);

        key.HasMaxLength(64);
        key.IsUnicode(false);
        key.IsFixedLength(true);
        key.ValueGenerated(ValueGenerated.Never);
        entity.PrimaryKey([nameof(ScimCursorReference.StorageKey)], fromDataAnnotation: true);
        entity.HasIndex([nameof(ScimCursorReference.ExpiresUtcTicks)]);
    }

    internal static void Validate(
        IReadOnlyModel model,
        string prefix
    )
    {
        var entity = model.FindEntityType(typeof(ScimCursorReference));
        if (entity?.GetScimTableName() != prefix + Suffix
            || entity.FindPrimaryKey()
                ?.Properties is not [{ Name: nameof(ScimCursorReference.StorageKey) }]
            || !entity
                .GetIndexes()
                .Any(index => index.Properties is [{ Name: nameof(ScimCursorReference.ExpiresUtcTicks) }]))
        {
            throw new InvalidOperationException("The SCIM cursor reference mapping is incomplete.");
        }
    }
}
