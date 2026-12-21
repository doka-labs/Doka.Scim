namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for a host-generated EF model of a unique SCIM attribute claim.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
[PrimaryKey(nameof(Claim))]
public sealed class ScimAttributeClaim : IScimStorageMetadata
{
    internal const string TableSuffix = "ScimUniqueAttributes";

    internal ScimAttributeClaim(
        string claim,
        string storageKey
    )
    {
        Claim = claim;
        StorageKey = storageKey;
    }

    internal string Claim { get; init; }
    internal string StorageKey { get; init; }

    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix,
        IConventionEntityTypeBuilder resource
    )
    {
        var entity = builder.RequiredEntity(typeof(ScimAttributeClaim), fromDataAnnotation: true);
        entity.ToTable(prefix + TableSuffix, fromDataAnnotation: true);
        foreach (var name in new[] { nameof(Claim), nameof(StorageKey) })
        {
            var property = entity.RequiredProperty(typeof(ScimAttributeClaim).GetStorageProperty(name));
            property.IsRequired(true);
            property.HasMaxLength(64);
            property.IsUnicode(false);
            property.IsFixedLength(true);
            property.ValueGenerated(ValueGenerated.Never);
        }

        var row = (IMutableEntityType)entity.Metadata;
        row.SetPrimaryKey([row.GetProperty(nameof(Claim))]);
        var owner = (IMutableEntityType)resource.Metadata;
        row.AddForeignKey([row.GetProperty(nameof(StorageKey))], owner.RequiredPrimaryKey(), owner)
            .DeleteBehavior = DeleteBehavior.Restrict;

        entity.HasIndex([nameof(StorageKey)]);
    }

    internal static bool Valid(
        IReadOnlyModel model,
        string prefix
    )
    {
        var entity = model.FindEntityType(typeof(ScimAttributeClaim));

        return entity?.GetScimTableName() == prefix + TableSuffix
            && entity.FindPrimaryKey()
                ?.Properties is [{ Name: nameof(Claim) }]
            && entity
                .GetForeignKeys()
                .Any(fk => fk.PrincipalEntityType.ClrType == typeof(ScimResourceRecord));
    }
}
