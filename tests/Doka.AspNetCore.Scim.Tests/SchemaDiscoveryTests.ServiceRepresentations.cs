namespace Doka.AspNetCore.Scim.Tests;

public sealed partial class SchemaDiscoveryTests
{
    private const string ConfigSchemaId = "urn:ietf:params:scim:schemas:core:2.0:ServiceProviderConfig";
    private const string TypeSchemaId = "urn:ietf:params:scim:schemas:core:2.0:ResourceType";
    private const string DataTypes = "string,boolean,decimal,integer,dateTime,binary,reference";
    private const string Mutabilities = "readOnly,readWrite,immutable,writeOnly";
    private const string Returns = "always,never,default,request";
    private const string Uniquenesses = "none,server,global";

    [Theory]
    [InlineData(
        "documentationUri",
        "reference",
        false,
        false,
        "readOnly",
        "default",
        true,
        "none")]
    [InlineData(
        "patch",
        "complex",
        false,
        true,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "patch.supported",
        "boolean",
        false,
        true,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "bulk",
        "complex",
        false,
        true,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "bulk.supported",
        "boolean",
        false,
        true,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "bulk.maxOperations",
        "integer",
        false,
        true,
        "readOnly",
        "default",
        null,
        "none")]
    [InlineData(
        "bulk.maxPayloadSize",
        "integer",
        false,
        true,
        "readOnly",
        "default",
        null,
        "none")]
    [InlineData(
        "filter",
        "complex",
        false,
        true,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "filter.supported",
        "boolean",
        false,
        true,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "filter.maxResults",
        "integer",
        false,
        true,
        "readOnly",
        "default",
        null,
        "none")]
    [InlineData(
        "changePassword",
        "complex",
        false,
        true,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "changePassword.supported",
        "boolean",
        false,
        true,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "sort",
        "complex",
        false,
        true,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "sort.supported",
        "boolean",
        false,
        true,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "authenticationSchemes",
        "complex",
        true,
        true,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "authenticationSchemes.name",
        "string",
        false,
        true,
        "readOnly",
        "default",
        false,
        "none")]
    [InlineData(
        "authenticationSchemes.description",
        "string",
        false,
        true,
        "readOnly",
        "default",
        false,
        "none")]
    [InlineData(
        "authenticationSchemes.specUri",
        "reference",
        false,
        false,
        "readOnly",
        "default",
        true,
        "none")]
    [InlineData(
        "authenticationSchemes.documentationUri",
        "reference",
        false,
        false,
        "readOnly",
        "default",
        true,
        "none")]
    public async Task GetSchema_ServiceProviderConfigAttribute_PublishesTheStandardCharacteristics(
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
        var published = await ReadRepresentedCharacteristicsAsync(ConfigSchemaId, path, cancellationToken);

        // Assert
        Assert.Equal(expected, published);
    }

    [Theory]
    [InlineData(
        "id",
        "string",
        false,
        false,
        "readOnly",
        "default",
        false,
        "none")]
    [InlineData(
        "name",
        "string",
        false,
        true,
        "readOnly",
        "default",
        true,
        "server")]
    [InlineData(
        "description",
        "string",
        false,
        false,
        "readOnly",
        "default",
        false,
        "none")]
    [InlineData(
        "endpoint",
        "reference",
        false,
        true,
        "readOnly",
        "default",
        true,
        "server")]
    [InlineData(
        "schema",
        "reference",
        false,
        true,
        "readOnly",
        "default",
        true,
        "none")]
    [InlineData(
        "schemaExtensions",
        "complex",
        true,
        false,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "schemaExtensions.schema",
        "reference",
        false,
        true,
        "readOnly",
        "default",
        true,
        "none")]
    [InlineData(
        "schemaExtensions.required",
        "boolean",
        false,
        true,
        "readOnly",
        "default",
        null,
        null)]
    public async Task GetSchema_ResourceTypeAttribute_PublishesTheStandardCharacteristics(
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
        var published = await ReadRepresentedCharacteristicsAsync(TypeSchemaId, path, cancellationToken);

        // Assert
        Assert.Equal(expected, published);
    }

    [Theory]
    [InlineData(
        "id",
        "string",
        false,
        true,
        "readOnly",
        "always",
        false,
        "none")]
    [InlineData(
        "name",
        "string",
        false,
        false,
        "readOnly",
        "default",
        false,
        "none")]
    [InlineData(
        "description",
        "string",
        false,
        false,
        "readOnly",
        "default",
        false,
        "none")]
    [InlineData(
        "attributes",
        "complex",
        true,
        true,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "attributes.name",
        "string",
        false,
        true,
        "readOnly",
        "default",
        true,
        "none")]
    [InlineData(
        "attributes.type",
        "string",
        false,
        true,
        "readOnly",
        "default",
        false,
        "none")]
    [InlineData(
        "attributes.multiValued",
        "boolean",
        false,
        true,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "attributes.description",
        "string",
        false,
        false,
        "readOnly",
        "default",
        true,
        "none")]
    [InlineData(
        "attributes.required",
        "boolean",
        false,
        true,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "attributes.canonicalValues",
        "string",
        true,
        false,
        "readOnly",
        "default",
        true,
        "none")]
    [InlineData(
        "attributes.caseExact",
        "boolean",
        false,
        false,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "attributes.mutability",
        "string",
        false,
        true,
        "readOnly",
        "default",
        true,
        "none")]
    [InlineData(
        "attributes.returned",
        "string",
        false,
        true,
        "readOnly",
        "default",
        true,
        "none")]
    [InlineData(
        "attributes.uniqueness",
        "string",
        false,
        false,
        "readOnly",
        "default",
        true,
        "none")]
    [InlineData(
        "attributes.referenceTypes",
        "string",
        true,
        false,
        "readOnly",
        "default",
        true,
        "none")]
    [InlineData(
        "attributes.subAttributes",
        "complex",
        true,
        false,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "attributes.subAttributes.name",
        "string",
        false,
        true,
        "readOnly",
        "default",
        true,
        "none")]
    [InlineData(
        "attributes.subAttributes.type",
        "string",
        false,
        true,
        "readOnly",
        "default",
        false,
        "none")]
    [InlineData(
        "attributes.subAttributes.multiValued",
        "boolean",
        false,
        true,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "attributes.subAttributes.description",
        "string",
        false,
        false,
        "readOnly",
        "default",
        true,
        "none")]
    [InlineData(
        "attributes.subAttributes.required",
        "boolean",
        false,
        true,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "attributes.subAttributes.canonicalValues",
        "string",
        true,
        false,
        "readOnly",
        "default",
        true,
        "none")]
    [InlineData(
        "attributes.subAttributes.caseExact",
        "boolean",
        false,
        false,
        "readOnly",
        "default",
        null,
        null)]
    [InlineData(
        "attributes.subAttributes.mutability",
        "string",
        false,
        true,
        "readOnly",
        "default",
        true,
        "none")]
    [InlineData(
        "attributes.subAttributes.returned",
        "string",
        false,
        true,
        "readOnly",
        "default",
        true,
        "none")]
    [InlineData(
        "attributes.subAttributes.uniqueness",
        "string",
        false,
        false,
        "readOnly",
        "default",
        true,
        "none")]
    [InlineData(
        "attributes.subAttributes.referenceTypes",
        "string",
        true,
        false,
        "readOnly",
        "default",
        true,
        "none")]
    public async Task GetSchema_SchemaAttribute_PublishesTheStandardCharacteristics(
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
        var published = await ReadRepresentedCharacteristicsAsync(MetaSchemaId, path, cancellationToken);

        // Assert
        Assert.Equal(expected, published);
    }

    [Theory]
    [InlineData("limits", "oauthbearertoken", "Bearer", "Test bearer authentication.")]
    [InlineData("links", "test", "Test", "Documentation")]
    public async Task GetConfiguration_AuthenticationScheme_PublishesTheRequiredNameAndDescription(
        string grant,
        string type,
        string name,
        string description
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("ServiceProviderConfig", grant, cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var scheme = Assert.Single(
            body
                .RootElement
                .GetProperty("authenticationSchemes")
                .EnumerateArray());

        Assert.Equal(type, Text(scheme, "type"));
        Assert.Equal(name, Text(scheme, "name"));
        Assert.Equal(description, Text(scheme, "description"));
    }

    [Theory]
    [InlineData(ConfigSchemaId, "documentationUri", "referenceTypes", "external")]
    [InlineData(ConfigSchemaId, "authenticationSchemes.specUri", "referenceTypes", "external")]
    [InlineData(ConfigSchemaId, "authenticationSchemes.documentationUri", "referenceTypes", "external")]
    [InlineData(TypeSchemaId, "endpoint", "referenceTypes", "uri")]
    [InlineData(TypeSchemaId, "schema", "referenceTypes", "uri")]
    [InlineData(TypeSchemaId, "schemaExtensions.schema", "referenceTypes", "uri")]
    [InlineData(MetaSchemaId, "attributes.type", "canonicalValues", DataTypes + ",complex")]
    [InlineData(MetaSchemaId, "attributes.mutability", "canonicalValues", Mutabilities)]
    [InlineData(MetaSchemaId, "attributes.returned", "canonicalValues", Returns)]
    [InlineData(MetaSchemaId, "attributes.uniqueness", "canonicalValues", Uniquenesses)]
    [InlineData(MetaSchemaId, "attributes.subAttributes.type", "canonicalValues", DataTypes)]
    [InlineData(MetaSchemaId, "attributes.subAttributes.mutability", "canonicalValues", Mutabilities)]
    [InlineData(MetaSchemaId, "attributes.subAttributes.returned", "canonicalValues", Returns)]
    [InlineData(MetaSchemaId, "attributes.subAttributes.uniqueness", "canonicalValues", Uniquenesses)]
    public async Task GetSchema_ServiceAttributeWithValueList_PublishesExactlyTheStandardValues(
        string schemaId,
        string path,
        string member,
        string values
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var expected = values
            .Split(',')
            .Order(StringComparer.Ordinal)
            .ToArray();

        // Act
        var published = await ReadRepresentedValuesAsync(schemaId, path, member, cancellationToken);

        // Assert
        Assert.Equal(
            expected,
            published
                .Order(StringComparer.Ordinal)
                .ToArray());
    }
}
