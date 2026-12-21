using System.Collections.Immutable;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimCustomValuePathSpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimCustomValuePathValues
{
    internal const string Restricted = "restricted";

    internal const string Current = "current";

    internal static class ReplacementLab
    {
        internal static readonly ScimProvisioningScope Scope = new("qualification", "selected-replacement", "writer");

        internal static readonly ScimResourceTypeDefinition Type = ScimIdentityResourceTypes.User;

        internal static readonly ImmutableArray<ScimPatchOperation> Operations = ScimPatchParser.Parse(
            ("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""u8
                + """{"op":"replace","path":"displayName","value":"committed"},"""u8
                + """{"op":"replace","path":"addresses[type eq \"work\"]","value":{"locality":"Berlin"}}]}"""u8)
            .ToArray(),
            Type);

        internal static readonly Dictionary<bool, ScimProvisioningScope> Writers = new()
        {
            [false] = Scope.WithWritePolicy((_, field) => field != "addresses.streetAddress"),
            [true] = Scope,
        };
    }

    internal static class CollectionLab
    {
        internal static readonly ScimResourceTypeDefinition Plain = new("Cafe", "/Sites", ScimIdentitySchemas.User);

        internal static readonly ScimResourceTypeDefinition Accented = new(
            "Caf\u00e9",
            "/Venues",
            ScimIdentitySchemas.User);

        internal static readonly ScimResourceTypeDefinition Partner = new(
            "field-profile/1",
            "/Partners",
            ScimIdentitySchemas.User) { Id = "Partner" };

        internal static readonly ScimProvisioningScope Scope =
            new ScimProvisioningScope("tenant", "distinct-collections", "reader").WithReferenceCatalog(
                new ScimResourceCatalog([Plain, Accented, Partner]));
    }

    internal static class JobsLab
    {
        internal static readonly ScimSchemaDefinition Schema = new(
            "urn:example:assignment",
            "Assignments",
            [
                new ScimAttributeDefinition(
                    "jobs",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("team", ScimAttributeType.Text),
                        new ScimAttributeDefinition("level", ScimAttributeType.WholeNumber),
                        new ScimAttributeDefinition("regions", ScimAttributeType.Text, multiValued: true),
                        new ScimAttributeDefinition("internalCode", ScimAttributeType.Text),
                        new ScimAttributeDefinition("primary", ScimAttributeType.Boolean),
                    ]),
            ]);

        internal static readonly ScimResourceTypeDefinition Type = new(
            "User",
            "/Users",
            ScimIdentitySchemas.User,
            [new ScimSchemaExtension(Schema, false)]);

        internal static readonly ScimProvisioningScope CurrentScope = new(
            "value-path-tenant",
            "value-path-source",
            "client");

        internal static readonly ScimProvisioningScope RestrictedScope =
            CurrentScope.WithReadPolicy((_, field) => field is not ("jobs.internalCode" or "jobs.primary"));

        // WHY: A sort by a list field reads the primary flag to choose the occurrence, so a sorting reader must be
        // able to read it; only the internal code stays hidden.
        internal static readonly ScimProvisioningScope SortingScope =
            CurrentScope.WithReadPolicy((_, field) => field != "jobs.internalCode");

        internal static readonly Dictionary<string, ScimProvisioningScope> Scopes = new(StringComparer.Ordinal)
        {
            [Current] = CurrentScope,
            [Restricted] = RestrictedScope,
            ["hidden-regions"] = RestrictedScope.WithReadPolicy((_, field) => field != "jobs.regions"),
        };
    }
}
