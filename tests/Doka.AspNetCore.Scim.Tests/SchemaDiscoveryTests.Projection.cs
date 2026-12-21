namespace Doka.AspNetCore.Scim.Tests;

public sealed partial class SchemaDiscoveryTests
{
    private const string MetaSchemaId = "urn:ietf:params:scim:schemas:core:2.0:Schema";

    [Fact]
    public async Task GetSchema_MetaSchema_DescribesTheNestedSubAttributeDescriptors()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = "Schemas/" + Uri.EscapeDataString(MetaSchemaId);

        // Act
        using var baseline = await GetAsync(path, "enterprise", cancellationToken);
        using var unprojected = await BodyAsync(baseline, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, baseline.StatusCode);
        var descriptor = AssertSingleNamed(unprojected.RootElement.GetProperty("attributes"), "attributes");
        var nested = AssertSingleNamed(descriptor.GetProperty("subAttributes"), "subAttributes");
        Assert.Contains(
            nested
                .GetProperty("subAttributes")
                .EnumerateArray(),
            item => item
                .GetProperty("name")
                .ValueEquals("name"));
    }

    [Theory]
    [InlineData("ServiceProviderConfig", "attributes=patch")]
    [InlineData("ServiceProviderConfig", "excludedAttributes=patch,authenticationSchemes.name")]
    [InlineData("Schemas", "attributes=attributes.name")]
    [InlineData("Schemas", "excludedAttributes=id,description,attributes.type")]
    [InlineData("Schemas/urn:ietf:params:scim:schemas:core:2.0:User", "attributes=name")]
    [InlineData("Schemas/urn:ietf:params:scim:schemas:core:2.0:User", "excludedAttributes=attributes")]
    [InlineData("ResourceTypes", "attributes=name,schemaExtensions.schema")]
    [InlineData("ResourceTypes/User", "excludedAttributes=name,schemaExtensions.required")]
    [InlineData("ResourceTypes/User", "attributes=name[")]
    public async Task GetDiscovery_AttributeSelection_IsIgnored(
        string path,
        string query
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var baseline = await GetAsync(path, "accounts", cancellationToken);
        using var unselected = await BodyAsync(baseline, cancellationToken);

        // Act
        using var response = await GetAsync(path + "?" + query, "accounts", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(JsonElement.DeepEquals(unselected.RootElement, body.RootElement));
    }

    [Theory]
    [InlineData("ServiceProviderConfig")]
    [InlineData("Schemas")]
    [InlineData("Schemas/urn:ietf:params:scim:schemas:core:2.0:User")]
    [InlineData("ResourceTypes")]
    [InlineData("ResourceTypes/User")]
    public async Task GetDiscovery_AttributesTogetherWithExcludedAttributes_IgnoresBothAndReturns200(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var baseline = await GetAsync(path, "accounts", cancellationToken);
        using var unselected = await BodyAsync(baseline, cancellationToken);

        // Act
        using var response = await GetAsync(
            path + "?attributes=schemas&excludedAttributes=meta",
            "accounts",
            cancellationToken);

        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(JsonElement.DeepEquals(unselected.RootElement, body.RootElement));
    }

    [Fact]
    public async Task GetConfiguration_AttributesSelectWithheldHelpUrls_DoesNotRestoreTheWithheldMetadata()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var select = await GetAsync(
            "ServiceProviderConfig?attributes=documentationUri,authenticationSchemes.type,"
            + "authenticationSchemes.documentationUri",
            "links-one",
            cancellationToken);

        using var selected = await BodyAsync(select, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, select.StatusCode);
        Assert.True(selected.RootElement.TryGetProperty("patch", out _));
        Assert.False(selected.RootElement.TryGetProperty("documentationUri", out _));
        var scheme = Assert.Single(
            selected
                .RootElement
                .GetProperty("authenticationSchemes")
                .EnumerateArray());

        Assert.False(scheme.TryGetProperty("documentationUri", out _));
    }
}
