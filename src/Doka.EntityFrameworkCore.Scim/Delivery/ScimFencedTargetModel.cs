namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Installs the receiver-side idempotency and sequence fence in the target application's own EF
/// model.</summary>
[PublicAPI]
public static class ScimFencedTargetModel
{
    extension(
        ModelBuilder builder
    )
    {
        /// <summary>Maps the target's durable fences and receipts with an optional table prefix.</summary>
        public ModelBuilder AddScimTargetReceipts(
            string prefix = ""
        )
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(prefix);
            var streams = builder.Entity<ScimTargetFenceRow>();
            streams.Property(row => row.Incarnation);
            streams.ToTable(prefix + "ScimTargetFences");
            streams.HasKey(row => row.Id);
            streams
                .Property(row => row.Id)
                .HasMaxLength(64)
                .IsUnicode(false)
                .ValueGeneratedNever();

            streams
                .Property(row => row.Sequence)
                .IsConcurrencyToken();

            var receipts = builder.Entity<ScimTargetProofRow>();
            receipts.Property(row => row.Stream);
            receipts.Property(row => row.Sequence);
            receipts.Property(row => row.Evidence);
            receipts.Property(row => row.Incarnation);
            receipts.Property(row => row.Exists);
            receipts.Property(row => row.Revision);
            receipts.Property(row => row.ManagementMarker);
            receipts.ToTable(prefix + "ScimTargetProofs");
            receipts.HasKey(row => row.Id);
            receipts
                .Property(row => row.Id)
                .HasMaxLength(64)
                .IsUnicode(false)
                .ValueGeneratedNever();

            // WHY: The receipts hold keys and markers of the store, whose own tables do not depend on the default
            // character set of their database either. Only the MariaDB and MySQL provider reads this annotation.
            ScimMySqlCharacterSet.Apply(streams.Metadata);
            ScimMySqlCharacterSet.Apply(receipts.Metadata);

            return builder;
        }
    }
}
