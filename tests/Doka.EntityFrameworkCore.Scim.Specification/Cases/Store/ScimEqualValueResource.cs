using System.Text.Encodings.Web;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>A User with one extension attribute per value type whose equality ignores the spelling.</summary>
internal static class ScimEqualValueResource
{
    internal const string Extension = "urn:example:params:scim:schemas:channel:2.0:Values";

    internal static JsonSerializerOptions Readable { get; } = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    internal static ScimResourceTypeDefinition Type { get; } = new(
        ScimIdentityResourceTypes.User.Name,
        ScimIdentityResourceTypes.User.Endpoint,
        ScimIdentityResourceTypes.User.BaseSchema,
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    Extension,
                    "Values",
                    [
                        new ScimAttributeDefinition("label", ScimAttributeType.Text, caseExact: false),
                        new ScimAttributeDefinition("code", ScimAttributeType.Text, caseExact: true),
                        new ScimAttributeDefinition("instant", ScimAttributeType.DateTime),
                        new ScimAttributeDefinition("link", ScimAttributeType.Reference, referenceTypes: ["uri"]),
                        new ScimAttributeDefinition("data", ScimAttributeType.Binary),
                        new ScimAttributeDefinition("weight", ScimAttributeType.FractionalNumber),
                        new ScimAttributeDefinition("tags", ScimAttributeType.Text, multiValued: true),
                        new ScimAttributeDefinition("note", ScimAttributeType.Text),
                    ]),
                false),
        ]);
}
