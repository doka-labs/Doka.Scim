using System.Collections.Immutable;
using Doka.Scim.Protocol.Credentials;
using Doka.Scim.Protocol.Patch;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimCustomCredentialTests
{
    private static readonly string[] s_patchSchemas = ["urn:ietf:params:scim:api:messages:2.0:PatchOp"];

    private static readonly ScimResourceTypeDefinition s_type = new(
        "Warehouse",
        "/Warehouses",
        new ScimSchemaDefinition(
            "urn:example:warehouse",
            "Warehouse",
            [
                new ScimAttributeDefinition("privateNote", ScimAttributeType.Text, returned: ScimReturned.Never),
                new ScimAttributeDefinition(
                    "privateUnique",
                    ScimAttributeType.Text,
                    mutability: ScimMutability.WriteOnly,
                    returned: ScimReturned.Never,
                    uniqueness: ScimUniqueness.Server),
                new ScimAttributeDefinition(
                    "privateIdentity",
                    ScimAttributeType.Text,
                    caseExact: false,
                    mutability: ScimMutability.Immutable,
                    returned: ScimReturned.Never),
                new ScimAttributeDefinition(
                    "routes",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("name", ScimAttributeType.Text, required: true),
                        new ScimAttributeDefinition(
                            "pin",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.WriteOnly,
                            returned: ScimReturned.Never,
                            required: true),
                    ]),
                new ScimAttributeDefinition(
                    "secrets",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    mutability: ScimMutability.WriteOnly,
                    returned: ScimReturned.Never,
                    subAttributes:
                    [new ScimAttributeDefinition("count", ScimAttributeType.WholeNumber, required: true)]),
            ]));

    private static readonly ScimProvisioningScope s_scope = new("tenant", "warehouse-import", "operator");

    private static ScimCustomAttributeBinding Binding(
        string id,
        ScimResourceTypeDefinition type
    ) => new(s_scope.TenantId, s_scope.SourceId, id, type.BaseSchema.Id);

    private static ImmutableArray<ScimPatchOperation> Operations(
        string operations,
        ScimResourceTypeDefinition type
    ) => ScimPatchParser.Parse(
        Encoding.UTF8.GetBytes(
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[""" + operations + "]}"),
        type);

    private sealed class Disclosure : IScimCustomFieldDisclosure
    {
        public List<string> Released { get; } = [];

        public string GetRevision(
            ScimProvisioningScope scope
        ) => "fixture-policy-v1";

        public bool CanRead(
            ScimProvisioningScope scope,
            string resourceId,
            string schemaId,
            string attributePath
        ) => scope.ActorId == "operator";

        public void Record(
            ScimProvisioningScope scope,
            string resourceId,
            string schemaId,
            string attributePath
        ) => Released.Add(attributePath);
    }

    private sealed class ClaimAuthority : IScimPrivateUniquenessAuthority
    {
        private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

        public byte[] CreateTag(
            ReadOnlySpan<byte> commitment
        ) => HMACSHA256.HashData(_key, commitment);
    }
}
