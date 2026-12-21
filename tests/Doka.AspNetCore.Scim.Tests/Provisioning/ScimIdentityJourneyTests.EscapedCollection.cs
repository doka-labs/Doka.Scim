namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string EscapedActor = "escaped";
    private const string EscapedBadgeCollection = "/escaped/A%20B/M%C3%BCnchen";
    private const string ReservedLabel = "M\u00fcnchen & # +";

    private const string ReservedLabelFilter = "label eq \"" + ReservedLabel + "\"";

    private static readonly ScimResourceTypeDefinition s_percentZero = new(
        "Literal",
        "/Tags%2500",
        new ScimSchemaDefinition(
            "urn:example:literal",
            "Literal",
            [new ScimAttributeDefinition("label", ScimAttributeType.Text)]));

    private static readonly ScimResourceTypeDefinition s_escaped = new(
        "Badge",
        "/A%20B/M%C3%BCnchen",
        new ScimSchemaDefinition(
            "urn:example:badge",
            "Badge",
            [
                new ScimAttributeDefinition("label", ScimAttributeType.Text),
                new ScimAttributeDefinition(
                    "links",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("$ref", ScimAttributeType.Reference, referenceTypes: ["Asset"]),
                    ]),
            ]));

    [Fact]
    public async Task GetResourceType_LiteralPercentZeroZero_PublishesTheEscapedEndpoint()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var description = await SendAsync(
            HttpMethod.Get,
            "/escaped/ResourceTypes/Literal",
            EscapedActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, description.StatusCode);
        using var descriptor = await ReadAsync(description, cancellationToken);
        Assert.Equal(
            "/Tags%2500",
            descriptor
                .RootElement
                .GetProperty("endpoint")
                .GetString());
    }

    [Fact]
    public async Task PostLiteralCollection_PublishedEndpoint_CreatesAReadableItemUnderIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "/escaped" + s_percentZero.Endpoint,
            EscapedActor,
            """{"schemas":["urn:example:literal"],"label":"stored"}""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var location = Assert.IsType<Uri>(created.Headers.Location, exactMatch: false);
        Assert.StartsWith("/escaped/Tags%2500/", location.AbsolutePath, StringComparison.Ordinal);
        using var read = await SendAsync(HttpMethod.Get, location.AbsolutePath, EscapedActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var item = await ReadAsync(read, cancellationToken);
        Assert.Equal(
            "stored",
            item
                .RootElement
                .GetProperty("label")
                .GetString());
    }

    [Fact]
    public async Task PostBadgeSearch_RelativeReferenceToMountedAsset_FindsTheBadgeByAbsoluteRef()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (assetId, badgeId) = await CreateLinkedBadgeAsync(cancellationToken);

        // Act
        using var search = await SendAsync(
            HttpMethod.Post,
            EscapedBadgeCollection + "/.search",
            EscapedActor,
            $$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],
            "filter":"links.$ref eq \"https://test.example/escaped/v2/Assets/{{{assetId}}}\""}
            """,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        using var matches = await ReadAsync(search, cancellationToken);
        Assert.Equal(
            badgeId,
            Assert
                .Single(
                    matches
                        .RootElement
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("id")
                .GetString());
    }

    [Fact]
    public async Task PatchBadge_RemoveLinkByAssetRefUnderAnotherVersionSegment_RemovesTheLink()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (assetId, badgeId) = await CreateLinkedBadgeAsync(cancellationToken);

        // Act
        using var removed = await SendAsync(
            HttpMethod.Patch,
            EscapedBadgeCollection + "/" + badgeId,
            EscapedActor,
            $$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
             "Operations":[{"op":"remove",
             "path":"links[$ref eq \"https://test.example/escaped/v9/Assets/{{{assetId}}}\"]"}]}
            """,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        using var reloaded = await SendAsync(
            HttpMethod.Get,
            EscapedBadgeCollection + "/" + badgeId,
            EscapedActor,
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, reloaded.StatusCode);
        using var after = await ReadAsync(reloaded, cancellationToken);
        Assert.False(after.RootElement.TryGetProperty("links", out _));
    }

    [Fact]
    public async Task GetResourceType_EscapedBadgeEndpoint_PublishesThePercentEncodedEndpoint()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var discovery = await SendAsync(
            HttpMethod.Get,
            "/escaped/ResourceTypes/Badge",
            EscapedActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        using var descriptor = await ReadAsync(discovery, cancellationToken);
        Assert.Equal(
            s_escaped.Endpoint,
            descriptor
                .RootElement
                .GetProperty("endpoint")
                .GetString());
    }

    [Fact]
    public async Task PostBadge_EscapedEndpoint_ReturnsAReadableLocationUnderIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await PostReservedLabelBadgeAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var first = await ReadAsync(created, cancellationToken);
        var path = EscapedBadgeCollection
            + "/"
            + first
                .RootElement
                .GetProperty("id")
                .GetString();

        Assert.Equal(
            path,
            Assert.IsType<Uri>(created.Headers.Location, exactMatch: false)
                .AbsolutePath);

        Assert.Equal(
            created.Headers.Location.AbsoluteUri,
            first
                .RootElement
                .GetProperty("meta")
                .GetProperty("location")
                .GetString());

        using var fetched = await SendAsync(HttpMethod.Get, path, EscapedActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
    }

    [Fact]
    public async Task PostBulk_AlternateEscapingOfTheEndpoint_CreatesAndPatchesUnderThePublishedEndpoint()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var bulk = await PostAlternateEscapingBulkAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, bulk.StatusCode);
        using var bulkResult = await ReadAsync(bulk, cancellationToken);
        var operations = bulkResult.RootElement.GetProperty("Operations");
        Assert.Equal(
            "201",
            operations[0]
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "200",
            operations[1]
                .GetProperty("status")
                .GetString());

        var secondPath = new Uri(
            Assert.IsType<string>(
                operations[0]
                    .GetProperty("location")
                    .GetString(),
                exactMatch: false)).AbsolutePath;

        Assert.StartsWith(EscapedBadgeCollection + "/", secondPath, StringComparison.Ordinal);
        using var second = await SendAsync(HttpMethod.Get, secondPath, EscapedActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
    }

    [Theory]
    [InlineData("/M%C3", "%2FM%C3")]
    [InlineData("%20", "%2520")]
    public async Task GetBadge_EncodedSeparatorOrDoubleEscapedEndpoint_Returns404(
        string published,
        string altered
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateBulkBadgeAsync(cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            path.Replace(published, altered, StringComparison.Ordinal),
            EscapedActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetBadges_DirectAndBulkCreatedBadges_ListsBoth()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var created = await PostReservedLabelBadgeAsync(cancellationToken);
        await CreateBulkBadgeAsync(cancellationToken);

        // Act
        using var list = await SendAsync(HttpMethod.Get, EscapedBadgeCollection, EscapedActor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var listing = await ReadAsync(list, cancellationToken);
        Assert.Equal(
            2,
            listing
                .RootElement
                .GetProperty("Resources")
                .GetArrayLength());
    }

    [Fact]
    public async Task PostBadgeSearch_LabelWithReservedCharacters_FindsOnlyThatBadge()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateReservedLabelBadgeAsync(cancellationToken);
        await CreateBulkBadgeAsync(cancellationToken);

        // Act
        using var search = await PostReservedLabelSearchAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        using var results = await ReadAsync(search, cancellationToken);
        Assert.Equal(
            id,
            Assert
                .Single(
                    results
                        .RootElement
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("id")
                .GetString());
    }

    [Fact]
    public async Task GetBadges_ReservedCharacterFilterInTheQuery_MatchesTheSearchResult()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateReservedLabelBadgeAsync(cancellationToken);
        await CreateBulkBadgeAsync(cancellationToken);
        using var search = await PostReservedLabelSearchAsync(cancellationToken);
        using var results = await ReadAsync(search, cancellationToken);

        // Act
        using var query = await SendAsync(
            HttpMethod.Get,
            EscapedBadgeCollection + "?startIndex=1&filter=" + Uri.EscapeDataString(ReservedLabelFilter),
            EscapedActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, query.StatusCode);
        using var queryResults = await ReadAsync(query, cancellationToken);
        Assert.True(JsonElement.DeepEquals(results.RootElement, queryResults.RootElement));
    }

    private async Task<(string? AssetId, string? BadgeId)> CreateLinkedBadgeAsync(
        CancellationToken cancellationToken
    )
    {
        using var asset = await SendAsync(
            HttpMethod.Post,
            "/escaped/Assets",
            EscapedActor,
            """{"schemas":["urn:example:asset"],"label":"reader"}""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, asset.StatusCode);
        using var resource = await ReadAsync(asset, cancellationToken);
        var assetId = resource
            .RootElement
            .GetProperty("id")
            .GetString();

        using var created = await SendAsync(
            HttpMethod.Post,
            EscapedBadgeCollection,
            EscapedActor,
            $$$"""
            {"schemas":["urn:example:badge"],"links":[{"$ref":"Assets/{{{assetId}}}"}]}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var badge = await ReadAsync(created, cancellationToken);

        return (assetId, badge
            .RootElement
            .GetProperty("id")
            .GetString());
    }

    private Task<HttpResponseMessage> PostReservedLabelBadgeAsync(
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Post,
        EscapedBadgeCollection,
        EscapedActor,
        """
        {"schemas":["urn:example:badge"],"label":"M\u00fcnchen & # +"}
        """,
        cancellationToken);

    private async Task<string?> CreateReservedLabelBadgeAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await PostReservedLabelBadgeAsync(cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var first = await ReadAsync(created, cancellationToken);

        return first
            .RootElement
            .GetProperty("id")
            .GetString();
    }

    private Task<HttpResponseMessage> PostAlternateEscapingBulkAsync(
        CancellationToken cancellationToken
    )
    {
        const string alternate = "/%41%20B/M%c3%bcnchen";

        return SendAsync(
            HttpMethod.Post,
            "/escaped/Bulk",
            EscapedActor,
            $$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"POST","path":"{{{alternate}}}","bulkId":"new","data":{"schemas":["urn:example:badge"],
            "label":"second"}},
            {"method":"PATCH","path":"{{{alternate}}}/bulkId:new",
            "data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
             "Operations":[{"op":"replace","path":"label","value":"updated"}]}}]}
            """,
            cancellationToken);
    }

    private async Task<string> CreateBulkBadgeAsync(
        CancellationToken cancellationToken
    )
    {
        using var bulk = await PostAlternateEscapingBulkAsync(cancellationToken);
        RequireOutcome(HttpStatusCode.OK, bulk.StatusCode);
        using var bulkResult = await ReadAsync(bulk, cancellationToken);

        return new Uri(
            Assert.IsType<string>(
                bulkResult
                    .RootElement
                    .GetProperty("Operations")[0]
                    .GetProperty("location")
                    .GetString(),
                exactMatch: false)).AbsolutePath;
    }

    private Task<HttpResponseMessage> PostReservedLabelSearchAsync(
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Post,
        EscapedBadgeCollection + "/.search",
        EscapedActor,
        $$"""{"schemas":"""
        + $$"""["urn:ietf:params:scim:api:messages:2.0:"""
        + $$"""SearchRequest"],"filter":{{JsonSerializer.Serialize(ReservedLabelFilter)}},"startIndex":1}""",
        cancellationToken);
}
