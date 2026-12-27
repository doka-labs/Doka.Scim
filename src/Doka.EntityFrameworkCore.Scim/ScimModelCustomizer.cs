namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimModelCustomizer : IModelCustomizer
{
    private readonly IModelCustomizer _inner;

    public ScimModelCustomizer(
        IModelCustomizer inner
    )
    {
        _inner = inner;
    }

    public void Customize(
        ModelBuilder modelBuilder,
        DbContext context
    )
    {
        var options = context.GetService<IDbContextOptions>();
        var binding = options.FindExtension<ScimStoreOptions>()
            ?.Binding;

        if (binding is null)
        {
            _inner.Customize(modelBuilder, context);
            return;
        }

        Configure(((IConventionModel)modelBuilder.Model).Builder, binding);
        if (context.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
        {
            var resources = modelBuilder.Entity<ScimResourceRecord>();
            resources
                .Property(row => row.ExternalId)
                .HasConversion<byte[]>()
                .HasColumnType("bytea");

            resources
                .Property(row => row.DisplayName)
                .HasConversion<byte[]>()
                .HasColumnType("bytea");

            modelBuilder
                .Entity<ScimGroupMemberRecord>()
                .Property(row => row.Display)
                .HasConversion<byte[]>()
                .HasColumnType("bytea");
        }

        if (ScimSqlServerTarget.RequireLevel(options) is { } level)
        {
            modelBuilder.HasAnnotation(ScimSqlServerTarget.Annotation, level);
        }

        ScimMembershipGraph.Configure(modelBuilder);

        var logicalTables = ScimTableBinding.Capture(modelBuilder.Model);
        _inner.Customize(modelBuilder, context);
        ScimTableBinding.RecordOverrides(modelBuilder.Model, logicalTables);
        if (context.Database.ProviderName == "Doka.EntityFrameworkCore.MySql")
        {
            ScimIdOrderPrefix.Configure((IConventionModel)modelBuilder.Model);

            // WHY: The graph conventions capture the table facts of the membership tables while the model is
            // finalized, so the character set is declared before that.
            ScimMySqlCharacterSet.Apply((IConventionModel)modelBuilder.Model);
        }

        binding.Validate(modelBuilder.Model);
    }

    internal static void Configure(
        IConventionModelBuilder modelBuilder,
        ScimModelBinding binding
    )
    {
        var entity = modelBuilder.Entity(typeof(ScimIdentityReservation), fromDataAnnotation: true)
            ?? throw new InvalidOperationException("The SCIM identity reservation entity cannot be registered.");

        entity.ToTable(binding.Table, fromDataAnnotation: true);
        var key = entity.Property(
                typeof(ScimIdentityReservation).GetStorageProperty(nameof(ScimIdentityReservation.ReservationKey)))
            ?? throw new InvalidOperationException("The SCIM identity reservation key cannot be registered.");

        key.HasMaxLength(64);
        key.IsUnicode(false);
        key.IsFixedLength(true);
        key.ValueGenerated(ValueGenerated.Never);
        ((IMutableProperty)key.Metadata).IsNullable = false;
        ((IMutableEntityType)entity.Metadata).SetPrimaryKey([(IMutableProperty)key.Metadata]);
        ScimAccountModel.Configure(modelBuilder, binding.Prefix);
        ScimResumeModel.Configure(modelBuilder, binding.Prefix);
        ScimIndexKeyEnvelope.Configure(modelBuilder, binding.Prefix);
        ScimSearchRateState.Configure(modelBuilder, binding.Prefix);
        ScimAdmissionState.Configure(modelBuilder, binding.Prefix);
        ScimCoordinationLock.Configure(modelBuilder, binding.Prefix);
        ScimTextOrderRecord.Configure(modelBuilder, binding.Prefix);
        ScimDeliveryModel.Configure(modelBuilder, binding.Prefix);
        ScimAsyncModel.Configure(modelBuilder, binding.Prefix);
        ScimSetModel.Configure(modelBuilder, binding.Prefix);
        ScimCursorModel.Configure(modelBuilder, binding.Prefix);
        ScimIdempotencyModel.Configure(modelBuilder, binding.Prefix);
        ScimProvisioningModel.Configure(modelBuilder, binding.Prefix, entity);
    }
}
