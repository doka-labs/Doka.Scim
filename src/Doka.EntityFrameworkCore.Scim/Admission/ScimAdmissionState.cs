namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimAdmissionState.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimAdmissionState : IScimStorageMetadata
{
    internal ScimAdmissionState() { }

    internal int Id { get; set; }
    internal long Revision { get; set; }
    internal string State { get; set; } = string.Empty;

    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix
    )
    {
        var entity = builder.Entity(typeof(ScimAdmissionState), fromDataAnnotation: true)
            ?? throw new InvalidOperationException("The shared SCIM capacity mapping is unavailable.");

        entity.ToTable(prefix + "ScimAdmissionState", fromDataAnnotation: true);
        entity
            .RequiredProperty(typeof(ScimAdmissionState).GetStorageProperty(nameof(Id)))
            .ValueGenerated(ValueGenerated.Never);

        entity.PrimaryKey([nameof(Id)], fromDataAnnotation: true);
        entity
            .RequiredProperty(typeof(ScimAdmissionState).GetStorageProperty(nameof(Revision)))
            .IsConcurrencyToken(true);

        ((IMutableEntityType)entity.Metadata).AddData(
        [
            new ScimAdmissionState
            {
                Id = 1,
                State = "{}",
            },
        ]);
    }
}
