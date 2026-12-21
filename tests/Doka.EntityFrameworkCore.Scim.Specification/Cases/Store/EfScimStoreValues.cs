namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic EfScimStoreSpecification would exist once per server type; the cases share one
// instance of each value.
internal static class EfScimStoreValues
{
    internal static readonly ScimProvisioningScope RestrictedIdentity =
        Scope.WithReadPolicy((_, path) => path is not ("userName" or "externalId" or "active"));

    internal static readonly ScimResourceTypeDefinition Teams = new("Team", "/Teams", ScimIdentitySchemas.Group);

    internal static readonly ScimResourceTypeDefinition Renamed = new("Team", "/Renamed", ScimIdentitySchemas.Group);

    internal static readonly ScimProvisioningScope TeamsScope = Scope
        .WithServiceBase(new Uri("https://scim.example"))
        .WithReferenceCatalog(new ScimResourceCatalog([Teams]));

    internal static readonly ScimProvisioningScope RenamedScope = Scope
        .WithServiceBase(new Uri("https://scim.example"))
        .WithReferenceCatalog(new ScimResourceCatalog([Renamed]));

    internal static readonly byte[] TeamBody =

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"Team"}"""u8.ToArray();

    internal static readonly string[] EquivalentNames = ["Alice", "ALICE"];

    internal static readonly ScimProvisioningScope SubjectScope =
        new ScimProvisioningScope("tenant", "source", "actor").WithServiceBase(new Uri("https://source.example/scim"));

    internal static readonly ScimResourceTypeDefinition RequiredExtensionType = new(
        "User",
        "/Staff",
        ScimIdentitySchemas.User,
        [new ScimSchemaExtension(ScimIdentitySchemas.EnterpriseUser, true)]);

    internal static readonly ScimProvisioningScope RequiredExtensionScope = new ScimProvisioningScope(
        "tenant",
        "source",
        "actor",
        referenceTypes: [RequiredExtensionType]).WithReferenceCatalog(ScimResourceCatalog.Standard);

    internal static readonly ScimUserCreate Alice = new("Alice", "ehr-17", "Alice Example", false);

    internal static readonly ScimProvisioningScope DisclosedDenial = new(
        "tenant",
        "source",
        "actor",
        discloseObjectDenial: true,
        canRead: (_, field) => field != "id");

    internal static ScimProvisioningScope Scope => new("tenant", "source", "actor");
}
