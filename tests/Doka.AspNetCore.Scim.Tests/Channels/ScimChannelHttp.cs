using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Channels;

/// <summary>
///     Arranges a provider host whose callers switch between the full channel and one restricted channel.
/// </summary>
internal static class ScimChannelHttp
{
    internal const string Restricted = "restricted";

    private const string Alice = """
        ,"displayName":"Alice","title":"Boss","nickName":"Al"
        """;

    /// <summary>Gets a policy that declares the restricted channel next to the full channel of the tenant.</summary>
    internal static ScimProviderTestPolicy Policy(
        ScimChannelOperations operations,
        Func<ScimResourceTypeDefinition, ScimChannelResourceGrant>? grant = null,
        bool requireIfMatch = false
    ) => new()
    {
        Capabilities = new ScimServiceCapabilities(
            [new ScimAuthenticationScheme("oauthbearertoken", "OAuth bearer token", "A test token.", Primary: true)]),
        ExtraChannels = catalog =>
        [
            new ScimChannel(
                Restricted,
                ScimChannelKind.Scim,
                operations,
                [],
                catalog
                    .ResourceTypes
                    .Select(grant ?? ScimTestChannels.Full)
                    .ToList())
            {
                TenantId = ScimProviderTestPolicy.TenantId,
                RequireIfMatch = requireIfMatch,
            },
        ],
    };

    /// <summary>Grants every user field except the title for writing and the nickName at all.</summary>
    internal static ScimChannelResourceGrant WithoutTitleWriteAndNickName(
        ScimResourceTypeDefinition type
    ) => ScimTestChannels.Except(type, path => path == "nickName", path => path is "nickName" or "title");

    /// <summary>Creates a user through the full channel, then runs every later request as the restricted one.</summary>
    internal static async Task<string> CreateAliceAsync(
        ScimProviderTestHost host,
        ScimProviderTestPolicy policy,
        CancellationToken cancellationToken
    )
    {
        var created = await host.CreateUserAsync("alice", cancellationToken, Alice);
        policy.ChannelOf = _ => Restricted;

        return created
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The arranged user has no id.");
    }

    internal static string Patch(
        string path,
        string value
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"{{path}}","value":"{{value}}"}]}
        """;

    internal static string Bulk(
        string operation
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[{{operation}}]}
        """;
}
