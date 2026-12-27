namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimIdempotencyModel
{
    private const int ProblemCodeLength = 64;
    private const int ResourceIdLength = 256;
    private const string Suffix = "ScimIdempotencyKeys";

    internal static void Configure(
        IConventionModelBuilder builder,
        string prefix
    )
    {
        var entity = builder.Entity(typeof(ScimIdempotencyReservation), fromDataAnnotation: true)
            ?? throw new InvalidOperationException("The SCIM idempotency key mapping cannot be registered.");

        entity.ToTable(prefix + Suffix, fromDataAnnotation: true);
        var type = typeof(ScimIdempotencyReservation);
        var key = entity.RequiredProperty(type.GetStorageProperty(nameof(ScimIdempotencyReservation.StorageKey)));
        var claim = entity.RequiredProperty(type.GetStorageProperty(nameof(ScimIdempotencyReservation.Claim)));
        claim.IsRequired(true);
        claim.HasMaxLength(32);
        claim.IsUnicode(false);
        entity.Property(type.GetStorageProperty(nameof(ScimIdempotencyReservation.ExpiresUtcTicks)));
        var fingerprint =
            entity.RequiredProperty(type.GetStorageProperty(nameof(ScimIdempotencyReservation.Fingerprint)));

        fingerprint.IsRequired(true);
        fingerprint.HasMaxLength(32);
        entity
            .RequiredProperty(type.GetStorageProperty(nameof(ScimIdempotencyReservation.Status)))
            .IsRequired(false);

        var resource = entity.RequiredProperty(type.GetStorageProperty(nameof(ScimIdempotencyReservation.ResourceId)));
        resource.IsRequired(false);
        resource.HasMaxLength(ResourceIdLength);
        var problem = entity.RequiredProperty(type.GetStorageProperty(nameof(ScimIdempotencyReservation.ProblemCode)));
        problem.IsRequired(false);
        problem.HasMaxLength(ProblemCodeLength);
        problem.IsUnicode(false);

        key.HasMaxLength(64);
        key.IsUnicode(false);
        key.IsFixedLength(true);
        key.ValueGenerated(ValueGenerated.Never);
        entity.PrimaryKey([nameof(ScimIdempotencyReservation.StorageKey)], fromDataAnnotation: true);
        entity.HasIndex([nameof(ScimIdempotencyReservation.ExpiresUtcTicks)]);
    }

    internal static void Validate(
        IReadOnlyModel model,
        string prefix
    )
    {
        var entity = model.FindEntityType(typeof(ScimIdempotencyReservation));
        if (entity?.GetScimTableName() != prefix + Suffix
            || entity.FindPrimaryKey()
                ?.Properties is not [{ Name: nameof(ScimIdempotencyReservation.StorageKey) }]
            || !entity
                .GetIndexes()
                .Any(index => index.Properties is [{ Name: nameof(ScimIdempotencyReservation.ExpiresUtcTicks) }]))
        {
            throw new InvalidOperationException("The SCIM idempotency key mapping is incomplete.");
        }
    }
}
