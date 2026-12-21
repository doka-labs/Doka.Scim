namespace Doka.Scim.ReferenceHost;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ReferenceContext : DbContext
{
    public ReferenceContext(
        DbContextOptions<ReferenceContext> options
    ) : base(options) { }

    public DbSet<ScimUser> ScimUsers => Set<ScimUser>();
    public DbSet<ScimGroup> ScimGroups => Set<ScimGroup>();

    internal static void Configure(
        DbContextOptionsBuilder builder,
        IConfiguration configuration,
        string? fallbackConnection = null
    )
    {
        var connection = configuration.GetConnectionString("Scim")
            ?? fallbackConnection ?? throw new InvalidOperationException("Set ConnectionStrings:Scim.");

        var setting = configuration["Scim:MariaDbVersion"];
        MySqlServerVersion? server = null;
        if (setting is not null)
        {
            if (!Version.TryParse(setting, out var version)
                || version.Revision >= 0)
            {
                throw new InvalidOperationException(
                    "Scim:MariaDbVersion requires a major.minor or major.minor.patch version.");
            }

            server = MySqlServerVersion.MariaDb(version);
        }

        builder.UseScimMySql(connection, "Reference_", server);
    }
}
