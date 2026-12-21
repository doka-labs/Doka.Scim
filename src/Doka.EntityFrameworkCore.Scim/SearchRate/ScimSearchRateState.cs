namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     CLR identity for host migrations and compiled models containing the temporal search budget ledger.
/// </summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimSearchRateState : IScimStorageMetadata
{
    internal const string Fence = "0000000000000000000000000000000000000000000000000000000000000000";

    internal ScimSearchRateState() { }

    internal string StorageKey { get; set; } = string.Empty;
    internal long Revision { get; set; }
    internal string Payload { get; set; } = string.Empty;

    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix
    )
    {
        var entity = builder.Entity(typeof(ScimSearchRateState), fromDataAnnotation: true)
            ?? throw new InvalidOperationException("The SCIM search rate ledger is unavailable.");

        entity.ToTable(prefix + "ScimSearchRateState", fromDataAnnotation: true);
        var key = entity.RequiredProperty(typeof(ScimSearchRateState).GetStorageProperty(nameof(StorageKey)));
        key.HasMaxLength(64);
        key.IsUnicode(false);
        key.IsFixedLength(true);
        key.ValueGenerated(ValueGenerated.Never);
        entity.PrimaryKey([nameof(StorageKey)], fromDataAnnotation: true);
        entity
            .RequiredProperty(typeof(ScimSearchRateState).GetStorageProperty(nameof(Payload)))
            .IsRequired(true);

        ((IMutableEntityType)entity.Metadata).AddData(
        [
            new ScimSearchRateState
            {
                StorageKey = Fence,
                Payload = "{}",
            },
        ]);
    }
}
