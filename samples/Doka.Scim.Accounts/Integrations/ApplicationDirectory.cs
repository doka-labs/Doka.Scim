namespace Doka.Scim.Accounts.Integrations;

internal sealed class ApplicationDirectory : DbContext
{
    public ApplicationDirectory(
        DbContextOptions<ApplicationDirectory> options
    ) : base(options) { }

    internal DbSet<DirectoryEntry> Entries => Set<DirectoryEntry>();

    protected override void OnModelCreating(
        ModelBuilder builder
    )
    {
        var entry = builder.Entity<DirectoryEntry>();
        entry.ToTable("ExampleDirectory");
        entry.HasKey(row => row.Subject);
        entry
            .Property(row => row.Subject)
            .HasMaxLength(64)
            .IsUnicode(false);

        entry.ComplexProperty(row => row.Profile);
        builder.AddScimTargetReceipts("Example_");
    }
}
