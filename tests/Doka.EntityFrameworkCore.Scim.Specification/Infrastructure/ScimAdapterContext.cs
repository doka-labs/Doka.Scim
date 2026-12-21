namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>The context of a host application that maps the SCIM tables next to its own.</summary>
internal sealed class ScimAdapterContext : DbContext
{
    public ScimAdapterContext(
        DbContextOptions<ScimAdapterContext> options
    ) : base(options) { }

    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        ScimDeviceDeleteModel.ConfigureModel(modelBuilder);
        ScimHostValue.ConfigureModel(modelBuilder);
    }
}
