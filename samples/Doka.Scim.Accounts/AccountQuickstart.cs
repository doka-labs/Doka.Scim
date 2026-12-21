namespace Doka.Scim.Accounts;

public static class AccountQuickstart
{
    public const string TablePrefix = "MyApp_";
    public const string Tenant = "example";

    /// <summary>A separate tenant whose users can take over the accounts of the home tenant, and the reverse.</summary>
    public const string PartnerTenant = "example-partner";

    public const string Source = "directory";
    public const string Target = "accounts";
    public const string Actor = "directory-provisioner";

    extension(
        IServiceCollection services
    )
    {
        public IServiceCollection AddQuickstartAccounts(
            string connectionString,
            string? approvedReadersGroup,
            bool includeIndirectReaders = false
        )
        {
            services.AddDbContext<AccountContext>(options => options.UseScimMySql(
                connectionString,
                TablePrefix,
                DemoServer.Version));

            services.AddScimResourceStore<AccountContext>();
            services.AddScimAccountProjection<AccountContext, ApplicationAccountHost>(
                new ScimAccountPolicy(
                    Tenant,
                    Target,
                    1,
                    Source,
                    approvedReadersGroup is null
                        ? []
                        :
                        [
                            new ScimGroupRight(
                                Source,
                                approvedReadersGroup,
                                "readership",
                                "reader",
                                IncludeIndirect: includeIndirectReaders),
                        ])
                {
                    // WHY: A person who moves between the tenants keeps the application account: the new user
                    // with the same externalId takes it over, and the link of the previous user ends.
                    LinkedTenants = [PartnerTenant],
                    Takeover = new ScimAccountTakeover(
                        new ScimFilterPath(null, "externalId", null),
                        [new ScimAccountInventory(PartnerTenant, Source), new ScimAccountInventory(Tenant, Source)]),
                });

            var profile = new ScimProfileMap<ApplicationAccount>(ScimIdentityResourceTypes.User, "account-profile", "1")
                .Text<UserProfile>(user => user.DisplayName, account => account.Name)
                .Convert(
                    "preferredLanguage",
                    account => account.Locale,
                    value => value
                        .GetString()
                        ?.ToUpperInvariant())
                .Compile();

            // WHY: A managed profile follows the account link, so the fields of a taken-over account come from
            // the new User without the application looking up a SCIM id.
            services.AddSingleton(profile);
            services.AddScimManagedProfile<AccountContext, ApplicationAccount>(
                new ScimManagedProfile<ApplicationAccount>(
                    Tenant,
                    Target,
                    1,
                    profile,
                    [
                        new ScimProfileOwner(nameof(ApplicationAccount.Name), [Source]),
                        new ScimProfileOwner(nameof(ApplicationAccount.Locale), [Source]),
                    ]));

            return services;
        }
    }

    // WHY: The profile map reads the record from the SCIM resource.
    [UsedImplicitly]
    private sealed record UserProfile(string? DisplayName);
}
