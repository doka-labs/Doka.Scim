using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimAdapterSpecification would exist once per server type; the cases share one
// instance of each value.
internal static class ScimAdapterValues
{
    // WHY: Static initializers of partial files run in an unspecified order, so the feed names its scope itself.
    internal static readonly ScimSetFeed EffectFeed = new(
        new ScimProvisioningScope("tenant", "idp", "host"),
        "effect-feed",
        "1",
        "issuer",
        "audience",
        "receiver");

    internal static readonly ScimApplicationEffect Effect = new(
        "tenant",
        "idp",
        "directory",
        "link",
        "first",
        "/Users/1",
        "op",
        "revision",
        1,
        1,
        1,
        1,
        true,
        new DateTimeOffset(
            2026,
            1,
            2,
            3,
            4,
            5,
            TimeSpan.Zero));

    internal static readonly ScimProvisioningScope Owning = new("membership", "primary", "directory");

    internal static readonly ScimProvisioningScope Foreign = new("membership", "secondary", "directory");

    internal static readonly string SharedBudget = new('A', 64);

    internal static readonly string ClientBudget = new('B', 64);

    internal static readonly ScimProvisioningScope Grant = new("tenant", "idp", "host");

    internal static readonly ScimProvisioningScope ServedGrant = Grant.WithServiceBase(
        new Uri("https://scim.example/scim/"));

    internal static class ClaimLab
    {
        internal static readonly ScimProvisioningScope Owner = new("tenant", "owner", "client");

        internal static readonly ScimProvisioningScope Independent = new("tenant", "independent", "client");

        internal static readonly ScimResourceTypeDefinition OriginalType = AssetType(ScimUniqueness.None);

        internal static readonly ScimResourceTypeDefinition ServerType = AssetType(ScimUniqueness.Server);

        internal static readonly ScimResourceTypeDefinition GlobalType = AssetType(ScimUniqueness.Global);

        internal static readonly byte[] Codes = ("""{"schemas":["urn:example:claim:Asset"],"codes":"""u8

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            + """["a\u0000e\u0301\ud83c\udf0d","A\u0000E\u0301\ud83c\udf0d"]}"""u8).ToArray();

        private static ScimResourceTypeDefinition AssetType(
            ScimUniqueness uniqueness
        ) => new(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition(
                "urn:example:claim:Asset",
                "Asset",
                [new ScimAttributeDefinition("codes", ScimAttributeType.Text, true, uniqueness: uniqueness)]));
    }
}
