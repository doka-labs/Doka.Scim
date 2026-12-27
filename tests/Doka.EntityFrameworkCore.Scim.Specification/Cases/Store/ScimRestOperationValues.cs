using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Conditions;
using Doka.Scim.Protocol.Importing;
using Doka.Scim.Protocol.Rest;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimRestOperationSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimRestOperationValues
{
    internal static readonly ScimRestResource Users = new(
        new ScimImportMap(
            ScimIdentityResourceTypes.User,
            [
                new ScimImportField(["number"], new ScimFilterPath(null, "externalId", null)),
                new ScimImportField(["login"], new ScimFilterPath(null, "userName", null)),
                new ScimImportField(["display"], new ScimFilterPath(null, "displayName", null)),
            ]),
        ["number"],
        new ScimFilterPath(null, "externalId", null));

    internal static readonly ScimRestResource Groups = new(
        new ScimImportMap(
            ScimIdentityResourceTypes.Group,
            [
                new ScimImportField(["id"], new ScimFilterPath(null, "externalId", null)),
                new ScimImportField(["name"], new ScimFilterPath(null, "displayName", null)),
            ]),
        ["id"],
        new ScimFilterPath(null, "externalId", null),
        ["people"]);

    internal static readonly ScimRestChannelOptions Channel = new("hr", Users, Groups);

    internal static readonly IDataProtectionProvider Protection = new ScimRetainedKeyRing();

    /// <summary>
    ///     Gets the channel services of the REST requests: one REST channel of the tenant with every operation and
    ///     every field, which every caller runs as.
    /// </summary>
    internal static readonly Lazy<ServiceProvider> Channels = new(() =>
    {
        var tenant = ScimResourceOperationValues.Scope.TenantId;

        return new ServiceCollection()
            .AddScimTestBudget()
            .AddLogging()
            .AddScimChannels(
                ScimResourceCatalog.Standard,
                channels => channels.Add(
                    new ScimChannel(
                        tenant,
                        ScimChannelKind.Rest,
                        ScimTestChannels.All,
                        [],
                        ScimResourceCatalog
                            .Standard
                            .ResourceTypes
                            .Select(ScimTestChannels.Full)
                            .ToList())
                    {
                        TenantId = tenant,
                    }))
            .AddSingleton<IScimChannelResolver>(new SingleChannel(tenant))
            .BuildServiceProvider();
    });

    /// <summary>The conditions of a request that may only create: <c>If-None-Match: *</c>.</summary>
    internal static readonly ScimConditionFields AbsentOnly = new(null, ["*"], null, null);

    /// <summary>Maps every caller to the one channel.</summary>
    private sealed class SingleChannel : IScimChannelResolver
    {
        private readonly string _channelId;

        internal SingleChannel(
            string channelId
        )
        {
            _channelId = channelId;
        }

        public string ResolveChannelId(
            ClaimsPrincipal caller
        ) => _channelId;
    }
}
