namespace Doka.Scim.Accounts;

// WHY: The Entity Framework tools create the factory at design time.
[UsedImplicitly]
internal sealed class DesignTimeContext : IDesignTimeDbContextFactory<AccountContext>
{
    public AccountContext CreateDbContext(
        string[] args
    )
    {
        var builder = new DbContextOptionsBuilder<AccountContext>();
        builder.UseScimMySql(
            Environment.GetEnvironmentVariable("ConnectionStrings__Scim") ?? "Server=localhost;Database=scim_design",
            AccountQuickstart.TablePrefix,
            DemoServer.Version);

        return new AccountContext(builder.Options);
    }
}
