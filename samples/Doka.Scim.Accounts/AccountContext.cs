namespace Doka.Scim.Accounts;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class AccountContext : DbContext
{
    public AccountContext(
        DbContextOptions<AccountContext> options
    ) : base(options) { }

    public DbSet<ApplicationAccount> Accounts => Set<ApplicationAccount>();
    public DbSet<ScimUser> ScimUsers => Set<ScimUser>();
    public DbSet<ScimGroup> ScimGroups => Set<ScimGroup>();
}
