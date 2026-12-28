namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>The versions of a host model, in the order a host releases them.</summary>
public enum ScimMigrationStage
{
    /// <summary>The host without SCIM tables.</summary>
    Host,

    /// <summary>The host with the SCIM store.</summary>
    Store,

    /// <summary>The host with the SCIM store and a further column and index of its own.</summary>
    HostChange,
}

/// <summary>
/// The context of a host whose migrations a case scaffolds. The generated sources name this type, so it is public.
/// </summary>
public sealed class ScimMigrationContext : DbContext
{
    /// <summary>Creates a context for one version of the host model.</summary>
    public ScimMigrationContext(
        DbContextOptions<ScimMigrationContext> options,
        ScimMigrationStage stage
    ) : base(options)
    {
        Stage = stage;
    }

    /// <summary>Gets the version of the host model.</summary>
    public ScimMigrationStage Stage { get; }

    /// <inheritdoc />
    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        var accounts = modelBuilder.Entity<ScimMigrationAccount>();
        accounts.ToTable("HostAccounts");
        accounts.HasKey(row => row.Id);
        accounts
            .Property(row => row.Id)
            .ValueGeneratedNever();

        accounts
            .Property(row => row.Name)
            .HasMaxLength(64);

        accounts.HasIndex(row => row.Name);
        if (Stage < ScimMigrationStage.HostChange)
        {
            accounts.Ignore(row => row.Department);

            return;
        }

        accounts
            .Property(row => row.Department)
            .HasMaxLength(64);

        accounts.HasIndex(row => row.Department);
    }
}

/// <summary>A row of the host that exists before the SCIM store.</summary>
public sealed class ScimMigrationAccount
{
    /// <summary>Gets the key.</summary>
    public int Id { get; init; }

    /// <summary>Gets the name.</summary>
    public string Name { get; init; } = "";

    /// <summary>Gets the department, which a later version of the host adds.</summary>
    public string? Department { get; init; }
}
