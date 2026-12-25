using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     Cases of the account rules: status, pauses, rights, links, overrides, generations and the retention of account
///     data. Each case runs through the public registration of one integration variant.
/// </summary>
public abstract partial class ScimAccountVariantRulesSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimAccountVariantRulesSpecification(
        TServer server
    ) : base(server) { }

    private static ScimProvisioningScope Hr => new("tenant", "hr", "admin");
    private static ScimProvisioningScope Csv => new("partner", "csv", "admin");
    private static ScimProvisioningScope PartnerHr => new("partner", "hr", "admin");
    private static ScimAccountIdentity Main => new("main", "incarnation-1");
    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    private Task<ScimAccountLab> StartAsync(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant = ScimAccountVariant.SameContext
    ) => ScimAccountLab.StartAsync(Server, databaseLevel, efLevel, variant, TestCancellationToken);

    /// <summary>Creates a policy of the leading HR source with the given rules.</summary>
    private static ScimAccountPolicy Policy(
        long generation,
        params ScimGroupRight[] rights
    ) => new("tenant", "app", generation, "hr", rights) { LinkedTenants = ["partner"] };
}
