using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Doka.EntityFrameworkCore.Scim.Specification;

internal sealed record KeyLayout(
    string UuidType,
    string WireCollation,
    bool ConvertUuidToBytes = false
)
{
    internal static readonly KeyLayout MariaDb = new("uuid", "utf8mb4_nopad_bin");
}

internal sealed class CandidateStore<TKey> : DbContext
    where TKey : struct
{
    public CandidateStore(
        DbContextOptions<CandidateStore<TKey>> options,
        KeyLayout? layout = null
    ) : base(options)
    {
        Layout = layout ?? KeyLayout.MariaDb;
    }

    internal KeyLayout Layout { get; }

    internal static string Prefix => typeof(TKey) == typeof(long)
        ? "Auto_"
        : "Uuid_";

    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        ConfigureResources(modelBuilder);
        ConfigureFields(modelBuilder);
        ConfigureMembers(modelBuilder);
    }

    private void ConfigureResources(
        ModelBuilder modelBuilder
    )
    {
        var resources = modelBuilder.Entity<CandidateResource<TKey>>();
        resources.ToTable(Prefix + "Resources");
        resources.HasKey(row => row.Key);
        resources.HasAlternateKey(row => new
        {
            row.Tenant,
            row.Source,
            row.Key,
        });

        resources
            .HasIndex(row => new
            {
                row.Tenant,
                row.Source,
                row.WireId,
            })
            .IsUnique();

        resources
            .Property(row => row.WireId)
            .HasMaxLength(100)
            .UseCollation(Layout.WireCollation);

        resources
            .Property(row => row.Kind)
            .HasMaxLength(16);

        ConfigureKey(resources.Property(row => row.Key), true);
    }

    private void ConfigureFields(
        ModelBuilder modelBuilder
    )
    {
        var fields = modelBuilder.Entity<CandidateField<TKey>>();
        fields.ToTable(Prefix + "Fields");
        fields.HasKey(row => new
        {
            row.Tenant,
            row.Source,
            row.ResourceKey,
            row.Attribute,
            row.Position,
        });

        fields
            .Property(row => row.Attribute)
            .HasMaxLength(32);

        fields.HasIndex(row => new
        {
            row.Tenant,
            row.Source,
            row.Attribute,
            row.Number,
            row.ResourceKey,
        });

        ConfigureKey(fields.Property(row => row.ResourceKey), false);
        fields
            .HasOne(row => row.Resource)
            .WithMany(row => row.Fields)
            .HasForeignKey(row => new
            {
                row.Tenant,
                row.Source,
                row.ResourceKey,
            })
            .HasPrincipalKey(row => new
            {
                row.Tenant,
                row.Source,
                row.Key,
            })
            .OnDelete(DeleteBehavior.NoAction);
    }

    private void ConfigureMembers(
        ModelBuilder modelBuilder
    )
    {
        var edges = modelBuilder.Entity<CandidateMember<TKey>>();
        edges.ToTable(Prefix + "Members");
        edges.HasKey(row => new
        {
            row.Tenant,
            row.Source,
            row.GroupKey,
            row.MemberKey,
        });

        ConfigureKey(edges.Property(row => row.GroupKey), false);
        ConfigureKey(edges.Property(row => row.MemberKey), false);
        edges
            .HasOne(row => row.Group)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.Tenant,
                row.Source,
                row.GroupKey,
            })
            .HasPrincipalKey(row => new
            {
                row.Tenant,
                row.Source,
                row.Key,
            })
            .OnDelete(DeleteBehavior.NoAction);

        edges
            .HasOne(row => row.Member)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.Tenant,
                row.Source,
                row.MemberKey,
            })
            .HasPrincipalKey(row => new
            {
                row.Tenant,
                row.Source,
                row.Key,
            })
            .OnDelete(DeleteBehavior.NoAction);
    }

    private void ConfigureKey(
        PropertyBuilder<TKey> property,
        bool primary
    )
    {
        if (typeof(TKey) == typeof(Guid))
        {
            property
                .HasColumnType(Layout.UuidType)
                .ValueGeneratedNever();

            if (Layout.ConvertUuidToBytes)
            {
                property.HasConversion(
                    new ValueConverter<Guid, byte[]>(value => value.ToByteArray(true), bytes => new Guid(bytes, true)));
            }
        }
        else if (primary)
        {
            property.ValueGeneratedOnAdd();
        }
    }
}

internal sealed class CandidateResource<TKey>
    where TKey : struct
{
    public TKey Key { get; init; }
    public int Tenant { get; init; }
    public int Source { get; set; }
    public required string WireId { get; init; }
    public required string Kind { get; init; }
    public int Revision { get; init; }
    public List<CandidateField<TKey>> Fields { get; } = [];
}

internal sealed class CandidateField<TKey>
    where TKey : struct
{
    public int Tenant { get; init; }
    public int Source { get; init; }
    public TKey ResourceKey { get; init; }
    public required string Attribute { get; init; }
    public int Position { get; init; }
    public int Number { get; init; }
    public required CandidateResource<TKey> Resource { get; init; }
}

internal sealed class CandidateMember<TKey>
    where TKey : struct
{
    public int Tenant { get; init; }
    public int Source { get; init; }
    public TKey GroupKey { get; init; }
    public TKey MemberKey { get; init; }
    public CandidateResource<TKey>? Group { get; init; }
    public CandidateResource<TKey>? Member { get; init; }
}
