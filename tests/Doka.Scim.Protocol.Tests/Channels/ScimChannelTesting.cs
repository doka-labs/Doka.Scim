using Doka.Scim.Protocol.Channels;
using Doka.Scim.Protocol.Provisioning;
using Microsoft.Extensions.Options;

namespace Doka.Scim.Protocol.Tests.Channels;

internal static class ScimChannelTesting
{
    internal const string BadgeSchema = "urn:example:params:scim:schemas:Badge";

    internal static ScimResourceCatalog Catalog { get; } = new(
    [
        ScimIdentityResourceTypes.User,
        ScimIdentityResourceTypes.Group,
        new ScimResourceTypeDefinition(
            "Badge",
            "/Badges",
            new ScimSchemaDefinition(
                BadgeSchema,
                "Badge",
                [new ScimAttributeDefinition("number", ScimAttributeType.Text)])),
    ]);

    internal static ScimChannel Channel(
        string id,
        ScimChannelOperations operations,
        params ScimChannelResourceGrant[] grants
    ) => new(id, ScimChannelKind.Scim, operations, [ScimChannelCallerMatch.ByIssuer("issuer", "azp", id)], grants);

    internal static List<string> Errors(
        params ScimChannel[] channels
    )
    {
        List<string> errors = [];
        _ = ScimChannelCompiler.Compile(channels.Select(channel => (Catalog, channel)), errors);

        return errors;
    }

    /// <summary>Starts the channels and returns the grants and ranks of the channels of one tenant.</summary>
    internal static IScimChannelFields Fields(
        string tenant,
        params ScimChannel[] channels
    ) => Registry(channels)
        .FieldsOf(tenant);

    /// <summary>Starts the channels, or fails with every start error they have.</summary>
    internal static ScimChannelRegistry Registry(
        params ScimChannel[] channels
    )
    {
        var configuration = new ScimChannelConfiguration();
        configuration.Entries.AddRange(channels.Select(channel => (Catalog, channel)));

        return new ScimChannelRegistry(Options.Create(configuration));
    }

    internal static ScimChannelResourcePolicy Compile(
        ScimChannel channel,
        ScimResourceTypeDefinition type
    )
    {
        List<string> errors = [];
        var policies = ScimChannelCompiler.Compile([(Catalog, channel)], errors);
        Assert.Empty(errors);
        var policy = policies[0]
            .Policy
            .For(type);

        Assert.NotNull(policy);

        return policy;
    }
}
