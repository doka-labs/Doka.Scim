namespace Doka.Scim.Accounts.Integrations;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class DemoStore : DbContext
{
    public DemoStore(
        DbContextOptions<DemoStore> options
    ) : base(options) { }
}
