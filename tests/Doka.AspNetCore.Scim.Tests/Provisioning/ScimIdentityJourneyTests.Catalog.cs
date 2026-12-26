namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private static readonly ScimSchemaDefinition s_assetFields = new(
        "urn:example:asset",
        "Asset",
        [
            new ScimAttributeDefinition("label", ScimAttributeType.Text),
            new ScimAttributeDefinition("displayName", ScimAttributeType.Text, returned: ScimReturned.Request),
            new ScimAttributeDefinition(
                "serials",
                ScimAttributeType.Text,
                multiValued: true,
                mutability: ScimMutability.Immutable),
            new ScimAttributeDefinition(
                "seal",
                ScimAttributeType.Complex,
                mutability: ScimMutability.Immutable,
                subAttributes:
                [
                    new ScimAttributeDefinition("code", ScimAttributeType.Text, caseExact: true),
                    new ScimAttributeDefinition("label", ScimAttributeType.Text),
                    new ScimAttributeDefinition("stamp", ScimAttributeType.Text, mutability: ScimMutability.ReadOnly),
                ]),
            Labels(ScimMutability.ReadOnly),
            new ScimAttributeDefinition("identifier", ScimAttributeType.Reference, referenceTypes: ["uri"]),
            new ScimAttributeDefinition("manual", ScimAttributeType.Reference, referenceTypes: ["external"]),
            new ScimAttributeDefinition("related", ScimAttributeType.Reference, referenceTypes: ["Asset"]),
            new ScimAttributeDefinition("mixed", ScimAttributeType.Reference, referenceTypes: ["external", "Asset"]),
            new ScimAttributeDefinition(
                "privateRelated",
                ScimAttributeType.Reference,
                requiresProtectedStorage: true,
                referenceTypes: ["Asset"]),
        ]);

    private static readonly ScimSchemaDefinition s_details = new(
        "urn:example:asset:details",
        "Details",
        [
            new ScimAttributeDefinition("colour", ScimAttributeType.Text),
            new ScimAttributeDefinition("related", ScimAttributeType.Reference, referenceTypes: ["Asset"]),
        ]);

    private static readonly ScimSchemaDefinition s_office = new(
        "https://schemas.example/office%2Ffloor",
        "Office",
        [new ScimAttributeDefinition("room", ScimAttributeType.Text)]);

    private static readonly ScimResourceTypeDefinition s_asset = new(
        "Asset",
        "/Assets",
        s_assetFields,
        [new ScimSchemaExtension(s_details, false), new ScimSchemaExtension(s_office, false)]);

    private static ScimAttributeDefinition Labels(
        ScimMutability stampMutability
    ) => new(
        "labels",
        ScimAttributeType.Complex,
        multiValued: true,
        subAttributes:
        [
            new ScimAttributeDefinition("label", ScimAttributeType.Text),
            new ScimAttributeDefinition("stamp", ScimAttributeType.Text, mutability: stampMutability),
        ]);

    private static bool CanReadJourneySchema(
        string? actor,
        string id
    ) => actor != "restricted" || id != s_details.Id;

    private sealed class CatalogGrant : IScimDiscoveryAccessResolver
    {
        private readonly Access _access;

        public CatalogGrant(
            Access access
        )
        {
            _access = access;
        }

        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        )
        {
            var name = caller.Identity?.Name;
            if (name == "no-discovery")
            {
                return ValueTask.FromResult<ScimDiscoveryAccess?>(null);
            }

            var capabilities = name is "features" or "password-off"
                ? new ScimServiceCapabilities(
                    [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Test bearer authentication.")],
                    name == "password-off",
                    false,
                    false,
                    false,
                    bulkMaxOperations: 0,
                    pagination: new ScimPaginationCapabilities(false, true, "index", null, null, null),
                    asyncRequest: "none") { Me = false }
                : _access.Capabilities;

            var serviceBase = _access.ServiceBase
                ?? name switch
                {
                    "badge-both" or "badge-lower" => s_badgeBase,
                    "escaped" => new Uri("https://test.example/escaped"),
                    _ => new Uri("https://test.example/scim/v2"),
                };

            return ValueTask.FromResult<ScimDiscoveryAccess?>(
                new ScimDiscoveryAccess(
                    "a",
                    "a",
                    serviceBase,
                    schema => CanReadJourneySchema(name, schema.Id),
                    (_, path) => path != _access.HiddenDiscoveryField,
                    resourceTypes: name switch
                    {
                        "badge-both" => [s_capitalBadge, s_lowerBadge],
                        "badge-lower" => [s_lowerBadge],
                        "matching-catalog" => [s_asset],
                        "different-type" => [new ScimResourceTypeDefinition("Asset", "/Assets", s_assetFields)],
                        "different-schema" =>
                        [
                            new ScimResourceTypeDefinition(
                                "Asset",
                                "/Assets",
                                new ScimSchemaDefinition(
                                    s_assetFields.Id,
                                    "Alternate",
                                    [new ScimAttributeDefinition("extra", ScimAttributeType.Text)])),
                        ],
                        "membership-bulk" => [s_site, s_employee],
                        "binary" => [s_binaryAsset, s_binaryUser],
                        "employee-key" => [s_employeeKeyUser],
                        "cache" => [s_asset, s_escaped, s_personRecord, ScimIdentityResourceTypes.User],
                        "cache-no-store" => [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group],
                        "device-catalog" => [ScimDeviceResourceTypes.Device, ScimDeviceResourceTypes.EndpointApp],
                        "escaped" => [s_asset, s_escaped, s_percentZero, ScimIdentityResourceTypes.User],
                        _ => [s_asset, s_escaped, ScimIdentityResourceTypes.User],
                    },
                    capabilities: capabilities));
        }
    }
}
