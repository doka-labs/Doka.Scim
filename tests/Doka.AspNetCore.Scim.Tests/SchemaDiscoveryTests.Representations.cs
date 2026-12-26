namespace Doka.AspNetCore.Scim.Tests;

public sealed partial class SchemaDiscoveryTests
{
    private const string UserSchemaId = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string GroupSchemaId = "urn:ietf:params:scim:schemas:core:2.0:Group";
    private const string EnterpriseSchemaId = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User";
    private const string DeviceSchemaId = "urn:ietf:params:scim:schemas:core:2.0:Device";
    private const string EndpointAppsSchemaId = "urn:ietf:params:scim:schemas:extension:endpointAppsExt:2.0:Device";

    [Theory]
    [InlineData(
        "userName",
        "string",
        false,
        true,
        "readWrite",
        "default",
        false,
        "server")]
    [InlineData(
        "name",
        "complex",
        false,
        false,
        "readWrite",
        "default",
        null,
        null)]
    [InlineData(
        "name.formatted",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "name.familyName",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "name.givenName",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "name.middleName",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "name.honorificPrefix",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "name.honorificSuffix",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "displayName",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "nickName",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "profileUrl",
        "reference",
        false,
        false,
        "readWrite",
        "default",
        true,
        "none")]
    [InlineData(
        "title",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "userType",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "preferredLanguage",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "locale",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "timezone",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "active",
        "boolean",
        false,
        false,
        "readWrite",
        "default",
        null,
        null)]
    [InlineData(
        "password",
        "string",
        false,
        false,
        "writeOnly",
        "never",
        true,
        "none")]
    [InlineData(
        "emails",
        "complex",
        true,
        false,
        "readWrite",
        "default",
        null,
        null)]
    [InlineData(
        "emails.value",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "emails.display",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "emails.type",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "emails.primary",
        "boolean",
        false,
        false,
        "readWrite",
        "default",
        null,
        null)]
    [InlineData(
        "phoneNumbers",
        "complex",
        true,
        false,
        "readWrite",
        "default",
        null,
        null)]
    [InlineData(
        "phoneNumbers.value",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "phoneNumbers.display",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "phoneNumbers.type",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "phoneNumbers.primary",
        "boolean",
        false,
        false,
        "readWrite",
        "default",
        null,
        null)]
    [InlineData(
        "ims",
        "complex",
        true,
        false,
        "readWrite",
        "default",
        null,
        null)]
    [InlineData(
        "ims.value",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "ims.display",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "ims.type",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "ims.primary",
        "boolean",
        false,
        false,
        "readWrite",
        "default",
        null,
        null)]
    [InlineData(
        "photos",
        "complex",
        true,
        false,
        "readWrite",
        "default",
        null,
        null)]
    [InlineData(
        "photos.value",
        "reference",
        false,
        false,
        "readWrite",
        "default",
        true,
        "none")]
    [InlineData(
        "photos.display",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "photos.type",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "photos.primary",
        "boolean",
        false,
        false,
        "readWrite",
        "default",
        null,
        null)]
    [InlineData(
        "addresses",
        "complex",
        true,
        false,
        "readWrite",
        "default",
        null,
        null)]
    [InlineData(
        "addresses.formatted",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "addresses.streetAddress",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "addresses.locality",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "addresses.region",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "addresses.postalCode",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "addresses.country",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "addresses.type",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "groups",
        "complex",
        true,
        false,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "groups.value",
        "string",
        false,
        false,
        "readOnly",
        "default",
        true,
        "none")]
    [InlineData(
        "groups.$ref",
        "reference",
        false,
        false,
        "readOnly",
        "default",
        true,
        "none")]
    [InlineData(
        "groups.display",
        "string",
        false,
        false,
        "readOnly",
        "default",
        false,
        "none")]
    [InlineData(
        "groups.type",
        "string",
        false,
        false,
        "readOnly",
        "default",
        false,
        "none")]
    [InlineData(
        "entitlements",
        "complex",
        true,
        false,
        "readWrite",
        "default",
        null,
        null)]
    [InlineData(
        "entitlements.value",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "entitlements.display",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "entitlements.type",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "entitlements.primary",
        "boolean",
        false,
        false,
        "readWrite",
        "default",
        null,
        null)]
    [InlineData(
        "roles",
        "complex",
        true,
        false,
        "readWrite",
        "default",
        null,
        null)]
    [InlineData(
        "roles.value",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "roles.display",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "roles.type",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "roles.primary",
        "boolean",
        false,
        false,
        "readWrite",
        "default",
        null,
        null)]
    [InlineData(
        "x509Certificates",
        "complex",
        true,
        false,
        "readWrite",
        "default",
        null,
        null)]
    [InlineData(
        "x509Certificates.value",
        "binary",
        false,
        false,
        "readWrite",
        "default",
        true,
        null)]
    [InlineData(
        "x509Certificates.display",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "x509Certificates.type",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        "x509Certificates.primary",
        "boolean",
        false,
        false,
        "readWrite",
        "default",
        null,
        null)]
    public async Task GetSchema_UserAttribute_PublishesTheStandardCharacteristics(
        string path,
        string type,
        bool multiValued,
        bool required,
        string mutability,
        string returned,
        bool? caseExact,
        string? uniqueness
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var expected = (type, multiValued, required, mutability, returned, caseExact, uniqueness);

        // Act
        var published = await ReadRepresentedCharacteristicsAsync(UserSchemaId, path, cancellationToken);

        // Assert
        Assert.Equal(expected, published);
    }

    [Theory]
    [InlineData(
        GroupSchemaId,
        "displayName",
        "string",
        false,
        true,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        GroupSchemaId,
        "members",
        "complex",
        true,
        false,
        "readWrite",
        "default",
        null,
        null)]
    [InlineData(
        GroupSchemaId,
        "members.value",
        "string",
        false,
        false,
        "immutable",
        "default",
        true,
        "none")]
    [InlineData(
        GroupSchemaId,
        "members.$ref",
        "reference",
        false,
        false,
        "immutable",
        "default",
        true,
        "none")]
    [InlineData(
        GroupSchemaId,
        "members.type",
        "string",
        false,
        false,
        "immutable",
        "default",
        false,
        "none")]
    [InlineData(
        GroupSchemaId,
        "members.display",
        "string",
        false,
        false,
        "immutable",
        "default",
        false,
        "none")]
    [InlineData(
        EnterpriseSchemaId,
        "employeeNumber",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        EnterpriseSchemaId,
        "costCenter",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        EnterpriseSchemaId,
        "organization",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        EnterpriseSchemaId,
        "division",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        EnterpriseSchemaId,
        "department",
        "string",
        false,
        false,
        "readWrite",
        "default",
        false,
        "none")]
    [InlineData(
        EnterpriseSchemaId,
        "manager",
        "complex",
        false,
        false,
        "readWrite",
        "default",
        null,
        null)]
    [InlineData(
        EnterpriseSchemaId,
        "manager.value",
        "string",
        false,
        false,
        "readWrite",
        "default",
        true,
        "none")]
    [InlineData(
        EnterpriseSchemaId,
        "manager.$ref",
        "reference",
        false,
        false,
        "readWrite",
        "default",
        true,
        "none")]
    [InlineData(
        EnterpriseSchemaId,
        "manager.displayName",
        "string",
        false,
        false,
        "readOnly",
        "default",
        false,
        "none")]
    public async Task GetSchema_GroupOrEnterpriseUserAttribute_PublishesTheStandardCharacteristics(
        string schemaId,
        string path,
        string type,
        bool multiValued,
        bool required,
        string mutability,
        string returned,
        bool? caseExact,
        string? uniqueness
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var expected = (type, multiValued, required, mutability, returned, caseExact, uniqueness);

        // Act
        var published = await ReadRepresentedCharacteristicsAsync(schemaId, path, cancellationToken);

        // Assert
        Assert.Equal(expected, published);
    }

    [Theory]
    [InlineData(UserSchemaId, "emails.type", "canonicalValues", "work,home,other")]
    [InlineData(UserSchemaId, "phoneNumbers.type", "canonicalValues", "work,home,mobile,fax,pager,other")]
    [InlineData(UserSchemaId, "ims.type", "canonicalValues", "aim,gtalk,icq,xmpp,msn,skype,qq,yahoo")]
    [InlineData(UserSchemaId, "photos.type", "canonicalValues", "photo,thumbnail")]
    [InlineData(UserSchemaId, "addresses.type", "canonicalValues", "work,home,other")]
    [InlineData(UserSchemaId, "groups.type", "canonicalValues", "direct,indirect")]
    [InlineData(UserSchemaId, "profileUrl", "referenceTypes", "external")]
    [InlineData(UserSchemaId, "photos.value", "referenceTypes", "external")]
    [InlineData(UserSchemaId, "groups.$ref", "referenceTypes", "Group")]
    [InlineData(GroupSchemaId, "members.$ref", "referenceTypes", "User,Group")]
    [InlineData(GroupSchemaId, "members.type", "canonicalValues", "User,Group")]
    [InlineData(EnterpriseSchemaId, "manager.$ref", "referenceTypes", "User")]
    public async Task GetSchema_ResourceAttributeWithValueList_PublishesEveryStandardValue(
        string schemaId,
        string path,
        string member,
        string values
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var published = await ReadRepresentedValuesAsync(schemaId, path, member, cancellationToken);

        // Assert
        Assert.Subset(
            published.ToHashSet(StringComparer.Ordinal),
            values
                .Split(',')
                .ToHashSet(StringComparer.Ordinal));
    }

    private async
        Task<(string Type, bool MultiValued, bool Required, string Mutability, string Returned, bool? CaseExact, string?
            Uniqueness)> ReadRepresentedCharacteristicsAsync(
            string schemaId,
            string path,
            CancellationToken cancellationToken
        )
    {
        using var response = await GetAsync("Schemas/" + schemaId, RepresentationGrant(schemaId), cancellationToken);
        response.EnsureSuccessStatusCode();
        using var body = await BodyAsync(response, cancellationToken);
        var descriptor = RepresentedDescriptor(body.RootElement, path);

        return (RequiredText(descriptor, "type"), descriptor
                .GetProperty("multiValued")
                .GetBoolean(), descriptor
                .GetProperty("required")
                .GetBoolean(), RequiredText(descriptor, "mutability"), RequiredText(descriptor, "returned"),
            descriptor.TryGetProperty("caseExact", out var caseExact)
                ? caseExact.GetBoolean()
                : null, descriptor.TryGetProperty("uniqueness", out var uniqueness)
                ? uniqueness.GetString()
                : null);
    }

    private async Task<string[]> ReadRepresentedValuesAsync(
        string schemaId,
        string path,
        string member,
        CancellationToken cancellationToken
    )
    {
        using var response = await GetAsync("Schemas/" + schemaId, RepresentationGrant(schemaId), cancellationToken);
        response.EnsureSuccessStatusCode();
        using var body = await BodyAsync(response, cancellationToken);

        return RepresentedDescriptor(body.RootElement, path)
            .GetProperty(member)
            .EnumerateArray()
            .Select(value => value.GetString() ?? throw new InvalidOperationException("A listed value is null."))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private static string RequiredText(
        JsonElement descriptor,
        string name
    ) => Text(descriptor, name) ?? throw new InvalidOperationException("The descriptor has no " + name + ".");

    private static JsonElement SingleNamed(
        JsonElement descriptors,
        string name
    ) => descriptors
        .EnumerateArray()
        .Single(item => Text(item, "name") == name);

    // WHY: The member-identities grant serves the User and Group types that the two core schemas name; the enterprise
    // grant serves every other schema.
    private static string RepresentationGrant(
        string schemaId
    ) => schemaId is GroupSchemaId or UserSchemaId
        ? "member-identities"
        : "enterprise";

    private static JsonElement RepresentedDescriptor(
        JsonElement schema,
        string path
    )
    {
        var segments = path.Split('.');
        var descriptor = SingleNamed(schema.GetProperty("attributes"), segments[0]);
        foreach (var segment in segments.Skip(1))
        {
            descriptor = SingleNamed(descriptor.GetProperty("subAttributes"), segment);
        }

        return descriptor;
    }
}
