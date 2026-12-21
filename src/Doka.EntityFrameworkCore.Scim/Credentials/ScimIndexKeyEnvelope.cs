namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for a protected operational index key in host migrations and compiled models.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimIndexKeyEnvelope : IScimStorageMetadata
{
    internal ScimIndexKeyEnvelope() { }
    internal string StorageKey { get; set; } = string.Empty;
    internal string Binding { get; set; } = string.Empty;
    internal byte[] Envelope { get; set; } = [];
    internal long Revision { get; set; }

    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix
    )
    {
        var entity = builder.RequiredEntity(typeof(ScimIndexKeyEnvelope), fromDataAnnotation: true);
        entity.ToTable(prefix + "ScimIndexKeyEnvelopes", fromDataAnnotation: true);
        var key = entity.RequiredProperty(typeof(ScimIndexKeyEnvelope).GetStorageProperty(nameof(StorageKey)));
        key.HasMaxLength(64);
        key.IsUnicode(false);
        key.IsFixedLength(true);
        key.ValueGenerated(ValueGenerated.Never);
        entity.PrimaryKey([nameof(StorageKey)], fromDataAnnotation: true);
        entity
            .RequiredProperty(typeof(ScimIndexKeyEnvelope).GetStorageProperty(nameof(Binding)))
            .IsRequired(true);

        entity
            .RequiredProperty(typeof(ScimIndexKeyEnvelope).GetStorageProperty(nameof(Envelope)))
            .IsRequired(true);

        entity
            .RequiredProperty(typeof(ScimIndexKeyEnvelope).GetStorageProperty(nameof(Revision)))
            .IsConcurrencyToken(true);
    }
}
