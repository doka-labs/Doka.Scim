using System.Globalization;
using Doka.AspNetCore.Scim.Credentials;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private static readonly string[] s_cacheBluetoothVersions = ["5.2"];

    private static readonly ScimResourceTypeDefinition s_privateType = new(
        "Badge",
        "/Badges",
        new ScimSchemaDefinition(
            "urn:example:badge",
            "Badge",
            [
                new ScimAttributeDefinition(
                    "material",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [new ScimAttributeDefinition("pin", ScimAttributeType.Text, requiresProtectedStorage: true)]),
                new ScimAttributeDefinition(
                    "choices",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("value", ScimAttributeType.Text),
                        new ScimAttributeDefinition(
                            "primary",
                            ScimAttributeType.Boolean,
                            requiresProtectedStorage: true),
                    ]),
                new ScimAttributeDefinition(
                    "privateChoices",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("value", ScimAttributeType.Text),
                        new ScimAttributeDefinition(
                            "primary",
                            ScimAttributeType.Boolean,
                            mutability: ScimMutability.ReadWrite,
                            returned: ScimReturned.Never),
                    ]),
                new ScimAttributeDefinition("tags", ScimAttributeType.Text, multiValued: true),
                new ScimAttributeDefinition("label", ScimAttributeType.Text),
                new ScimAttributeDefinition("issuer", ScimAttributeType.Text, returned: ScimReturned.Request),
                TestContactList("sealedContacts", ScimReturned.Default),
                TestContactList("privateContacts", ScimReturned.Never),
                new ScimAttributeDefinition(
                    "privateContact",
                    ScimAttributeType.Complex,
                    returned: ScimReturned.Never,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("code", ScimAttributeType.Text, required: true),
                        new ScimAttributeDefinition("note", ScimAttributeType.Text),
                        new ScimAttributeDefinition(
                            "stamp",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.Immutable),
                    ]),
                new ScimAttributeDefinition("privateNote", ScimAttributeType.Text, returned: ScimReturned.Never),
            ]));

    private static ScimAttributeDefinition TestContactList(
        string name,
        ScimReturned returned
    ) => new(
        name,
        ScimAttributeType.Complex,
        multiValued: true,
        returned: returned,
        requiresProtectedStorage: true,
        subAttributes:
        [
            new ScimAttributeDefinition("value", ScimAttributeType.Text),
            new ScimAttributeDefinition("note", ScimAttributeType.Text),
        ]);

    private static ScimDeviceCredentialStore CreateCacheTestCredentials(
        CacheCredentialReader grants
    ) => new(
        new ScimDeviceCredentialProtection(new EphemeralDataProtectionProvider()),
        disclosure: grants,
        customDisclosure: grants);

    private sealed class CacheCredentialReader : IScimCustomFieldDisclosure, IScimDeviceCredentialDisclosure
    {
        internal int Generation { get; set; }
        internal bool ChangeOnRelease { get; set; }
        internal string? DeniedCustomField { get; set; }

        public string GetRevision(
            ScimProvisioningScope scope
        ) => Generation.ToString(CultureInfo.InvariantCulture);

        public bool CanRead(
            ScimProvisioningScope scope,
            string resourceId,
            string schemaId,
            string attribute
        ) => Generation % 2 == 0
            && scope.ActorId is "cache" or "cache-no-store"
            && (scope.ActorId != "cache-no-store" || attribute != DeniedCustomField);

        public void Record(
            ScimProvisioningScope scope,
            string resourceId,
            string schemaId,
            string attributePath
        )
        {
            if (ChangeOnRelease)
            {
                Generation++;
                ChangeOnRelease = false;
            }
        }
    }
}
