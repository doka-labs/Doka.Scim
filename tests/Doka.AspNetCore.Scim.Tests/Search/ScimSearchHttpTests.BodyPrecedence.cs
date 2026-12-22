namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on POST search bodies that override URI parameters and on confidential filter operands.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    [Theory]
    [InlineData("startIndex", "first", null)]
    [InlineData("sortOrder", "sideways", null)]
    [InlineData("sortBy", "name..givenName", "invalidFilter")]
    [InlineData("filter", "userName eq", "invalidFilter")]
    [InlineData("cursor", "opaque/value", "invalidCursor")]
    [InlineData("cursor", "opaque\u00e9", "invalidCursor")]
    public async Task PostSearch_BodyOverridingAMalformedUriValue_IsRejectedWithoutResources(
        string field,
        string invalid,
        string? scimType
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var body = OverridingBody(field);

        // Act
        using var rejected = await SendAsync(
            "Users/.search?" + field + "=" + Uri.EscapeDataString(invalid),
            "body-priority",
            body,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        var error = await BodyAsync(rejected, cancellationToken);
        Assert.Equal(scimType, (string?)error["scimType"]);
        Assert.False(error.ContainsKey("Resources"));
    }

    [Theory]
    [InlineData("startIndex")]
    [InlineData("sortOrder")]
    [InlineData("sortBy")]
    [InlineData("filter")]
    [InlineData("cursor")]
    public async Task PostSearch_BodyOverridingAWellFormedUriValue_IsAccepted(
        string field
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var body = OverridingBody(field);
        var uriValue = body[field]
                ?.ToString()
            ?? string.Empty;

        // Act
        using var accepted = await SendAsync(
            "Users/.search?" + field + "=" + Uri.EscapeDataString(uriValue),
            "body-priority",
            body,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public async Task PostSearch_OverriddenUriFilterOverTheConditionLimit_IsRejectedNamingTheLimit()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        App.Services.GetRequiredService<FixturePolicies>()
            .FilterLimits = new ScimFilterLimits(maximumConditions: 1);

        // Act
        using var tooMany = await SendAsync(
            "Users/.search?filter=" + Uri.EscapeDataString("active pr and userName pr"),
            "body-priority",
            PresenceSearch(),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        var error = await BodyAsync(tooMany, cancellationToken);
        Assert.Contains("maximum 1", (string?)error["detail"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task PostSearch_OverriddenUriFilterOnAPassword_IsForbiddenAsSensitive()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        App.Services.GetRequiredService<FixturePolicies>()
            .FilterLimits = new ScimFilterLimits(maximumConditions: 1);

        // Act
        using var sensitive = await SendAsync(
            "Users/.search?filter=" + Uri.EscapeDataString("password eq \"synthetic\""),
            "body-priority",
            PresenceSearch(),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, sensitive.StatusCode);
        Assert.Equal("sensitive", (string?)(await BodyAsync(sensitive, cancellationToken))["scimType"]);
    }

    [Fact]
    public async Task PostSearch_ContinuationWithAnotherOverriddenUriCount_IsRejectedAsInvalidCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var continuation = await ArrangeBodyCountContinuationAsync(cancellationToken);

        // Act
        using var changed = await SendAsync(
            "Users/.search?count=8",
            "body-priority",
            continuation.Search,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, changed.StatusCode);
        Assert.Equal("invalidCursor", (string?)(await BodyAsync(changed, cancellationToken))["scimType"]);
    }

    [Fact]
    public async Task PostSearch_FirstPageWithAMalformedOverriddenUriCount_IsRejected()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "first", "second");
        var search = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["count"] = 1,
        };

        // Act
        using var invalidInitial = await SendAsync(
            "Users/.search?count=bad",
            "body-priority",
            search,
            cancellationToken);

        // Assert
        var error = await BodyAsync(invalidInitial, cancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, invalidInitial.StatusCode);
        Assert.Null(error["scimType"]);
        Assert.Equal("Expected an integer search value.", (string?)error["detail"]);
    }

    [Fact]
    public async Task PostSearch_ContinuationWithTheSameOverriddenUriCount_ReturnsTheNextResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var continuation = await ArrangeBodyCountContinuationAsync(cancellationToken);

        // Act
        using var valid = await SendAsync(
            "Users/.search?count=9",
            "body-priority",
            continuation.Search,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        Assert.NotEqual(
            continuation.FirstId,
            (string?)(await BodyAsync(valid, cancellationToken))["Resources"]?[0]?["id"]);
    }

    [Fact]
    public async Task PostSearch_BodyProjectionOverridingAUriProjection_IsRejectedWithoutScimTypeOrResources()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "first", "second");
        var search = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["count"] = 1,
            ["excludedAttributes"] = new JsonArray("displayName"),
        };

        // Act
        using var projection = await SendAsync(
            "Users/.search?excludedAttributes=userName",
            "body-priority",
            search,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, projection.StatusCode);
        var error = await BodyAsync(projection, cancellationToken);
        Assert.False(error.ContainsKey("scimType"));
        Assert.False(error.ContainsKey("Resources"));
    }

    [Theory]
    [InlineData("emails[value eq \"person@example.test\"]")]
    [InlineData("not (name.familyName eq \"Confidential\")")]
    [InlineData("password eq \"Confidential\"")]
    [InlineData("userName eq \"person@example.test\"")]
    [InlineData("externalId eq \"HostProtected\"")]
    [InlineData("EXTERNALID eq \"HostProtected\"")]
    [InlineData("urn:ietf:params:scim:schemas:core:2.0:User:ExternalId eq \"HostProtected\"")]
    [InlineData("roles eq \"Confidential\"")]
    [InlineData("roles.value eq \"Confidential\"")]
    [InlineData("roles[value eq \"Confidential\"]")]
    public async Task List_ConfidentialFilterOperandInTheRequestUri_IsForbiddenWithoutEchoingIt(
        string filter
    )
    {
        // Arrange
        var url = "Users?filter=" + Uri.EscapeDataString(filter);

        // Act
        var reply = await ReplyAsync(url, "privacy", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, reply.Status);
        Assert.Equal("sensitive", reply.ScimType);
        Assert.DoesNotContain("Confidential", (string?)reply.Body["detail"], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("emails[value eq \"person@example.test\"]")]
    [InlineData("not (name.familyName eq \"Confidential\")")]
    [InlineData("userName eq \"person@example.test\"")]
    [InlineData("externalId eq \"HostProtected\"")]
    [InlineData("EXTERNALID eq \"HostProtected\"")]
    [InlineData("urn:ietf:params:scim:schemas:core:2.0:User:ExternalId eq \"HostProtected\"")]
    [InlineData("roles eq \"Confidential\"")]
    [InlineData("roles.value eq \"Confidential\"")]
    [InlineData("roles[value eq \"Confidential\"]")]
    public async Task PostSearch_ConfidentialFilterOperandInTheBody_IsAccepted(
        string filter
    )
    {
        // Arrange
        var search = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["filter"] = filter,
        };

        // Act
        using var accepted = await SendAsync("Users/.search", "privacy", search, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    private static JsonObject OverridingBody(
        string field
    ) => new()
    {
        ["schemas"] = new JsonArray(SearchSchema),
        [field] = field switch
        {
            "startIndex" => 1,
            "sortOrder" => "ascending",
            "sortBy" => "userName",
            "cursor" => string.Empty,
            _ => "userName pr",
        },
    };

    private static JsonObject PresenceSearch() => new()
    {
        ["schemas"] = new JsonArray(SearchSchema),
        ["filter"] = "userName pr",
    };

    /// <summary>
    /// Creates two users, reads the first page with a body count of one under the URI count nine and returns the
    /// search that continues from it.
    /// </summary>
    private async Task<BodyCountContinuation> ArrangeBodyCountContinuationAsync(
        CancellationToken cancellationToken
    )
    {
        await CreateUsersAsync(cancellationToken, "first", "second");
        var search = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["count"] = 1,
        };

        using var first = await SendAsync("Users/.search?count=9", "body-priority", search, cancellationToken);
        first.EnsureSuccessStatusCode();
        var page = await BodyAsync(first, cancellationToken);
        search["cursor"] = CursorOf(page, "nextCursor");

        return new BodyCountContinuation(search, (string?)page["Resources"]?[0]?["id"]);
    }

    /// <summary>The search that continues from a first page and the id of the resource on that page.</summary>
    private sealed record BodyCountContinuation(
        JsonObject Search,
        string? FirstId
    );
}
