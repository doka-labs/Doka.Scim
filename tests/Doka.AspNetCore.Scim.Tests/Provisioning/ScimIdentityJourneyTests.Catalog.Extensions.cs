namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string SealedAsset = """
        {"schemas":["urn:example:asset"],"SEAL":{"CODE":"Stra\u00dfe","LABEL":"Stra\u00dfe"}}
        """;

    [Fact]
    public async Task GetCustomSchema_EscapedHttpsExtensionIdentifier_ReturnsThatSchema()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = "/custom/Schemas/" + Uri.EscapeDataString(s_office.Id);

        // Act
        using var description = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, description.StatusCode);
        using var schema = await ReadAsync(description, cancellationToken);
        Assert.Equal(
            s_office.Id,
            schema
                .RootElement
                .GetProperty("id")
                .GetString());
    }

    [Fact]
    public async Task PatchCustomResource_HttpsExtensionField_ReplacesTheValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateOfficeAssetAsync(cancellationToken);
        var body = $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace",
            "path":"{{s_office.Id}}:room","value":"updated"}]}
            """;

        // Act
        using var update = await SendAsync(HttpMethod.Patch, "/custom/Assets/" + id, "cache", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
    }

    [Fact]
    public async Task SearchCustomResources_FilterAndAttributesOnHttpsExtensionField_ReturnsThePatchedValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateOfficeAssetAsync(cancellationToken);
        using var update = await SendAsync(
            HttpMethod.Patch,
            "/custom/Assets/" + id,
            "cache",
            $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace",
            "path":"{{s_office.Id}}:room","value":"updated"}]}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.OK, update.StatusCode);
        var field = s_office.Id + ":room";
        var query = "/custom/Assets?startIndex=1&attributes=id,"
            + Uri.EscapeDataString(field)
            + "&filter="
            + Uri.EscapeDataString(field + " eq \"updated\"");

        // Act
        using var response = await SendAsync(HttpMethod.Get, query, "cache", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var page = await ReadAsync(response, cancellationToken);
        var hit = Assert.Single(
            page
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            id,
            hit
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            "updated",
            hit
                .GetProperty(s_office.Id)
                .GetProperty("room")
                .GetString());
    }

    private async Task<string> CreateOfficeAssetAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "/custom/Assets",
            "cache",
            $$$"""
            {"schemas":["urn:example:asset","{{{s_office.Id}}}"],"{{{s_office.Id}}}":{"room":"initial"}}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var receipt = await ReadAsync(created, cancellationToken);

        return Assert.IsType<string>(
            receipt
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);
    }

    [Fact]
    public async Task GetCustomSchema_SealSubattributes_PublishesCaseExactPerField()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var discovery = await SendAsync(
            HttpMethod.Get,
            "/custom/Schemas/urn:example:asset",
            "source-a",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        using var schema = await ReadAsync(discovery, cancellationToken);
        var seal = Assert.Single(
            schema
                .RootElement
                .GetProperty("attributes")
                .EnumerateArray(),
            field => field
                .GetProperty("name")
                .ValueEquals("seal"));

        var children = seal
            .GetProperty("subAttributes")
            .EnumerateArray()
            .ToDictionary(field => Assert.IsType<string>(
                field
                    .GetProperty("name")
                    .GetString(),
                exactMatch: false));

        Assert.True(
            children["code"]
                .GetProperty("caseExact")
                .GetBoolean());

        Assert.False(
            children["label"]
                .GetProperty("caseExact")
                .GetBoolean());
    }

    [Fact]
    public async Task PostCustomResource_UpperCaseSubattributeNames_RetainsTheSubmittedValueSpelling()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(HttpMethod.Post, "/custom/Assets", "cache", SealedAsset, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var receipt = await ReadAsync(created, cancellationToken);
        using var loaded = await SendAsync(
            HttpMethod.Get,
            "/custom/Assets/"
            + receipt
                .RootElement
                .GetProperty("id")
                .GetString(),
            "cache",
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, loaded.StatusCode);
        using var stored = await ReadAsync(loaded, cancellationToken);
        Assert.Equal(
            "Stra\u00dfe",
            stored
                .RootElement
                .GetProperty("seal")
                .GetProperty("code")
                .GetString());
    }

    [Theory]
    [InlineData("SEAL.CODE", "Stra\u00dfe", 1)]
    [InlineData("seal.code", "STRASSE", 0)]
    [InlineData("SEAL.LABEL", "STRASSE", 1)]
    public async Task SearchCustomResources_FilterOnCaseExactOrCaseInsensitiveSubattribute_MatchesByPublishedCaseExact(
        string field,
        string value,
        int count
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateSealedAssetAsync(cancellationToken);
        var filter = field + " eq " + JsonSerializer.Serialize(value);

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            "/custom/Assets?startIndex=1&filter=" + Uri.EscapeDataString(filter),
            "cache",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var page = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            count,
            page
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());

        var hits = page.RootElement.GetProperty("Resources");
        Assert.Equal(count, hits.GetArrayLength());
        Assert.All(
            hits.EnumerateArray(),
            hit => Assert.Equal(
                id,
                hit
                    .GetProperty("id")
                    .GetString()));
    }

    private async Task<string> CreateSealedAssetAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(HttpMethod.Post, "/custom/Assets", "cache", SealedAsset, cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var receipt = await ReadAsync(created, cancellationToken);

        return Assert.IsType<string>(
            receipt
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);
    }
}
