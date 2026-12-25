namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimSearchHttpTests
{
    private const string PaginationCaller = "cap-time";

    [Fact]
    public async Task ServiceProviderConfig_StandaloneDefaults_PublishesTheCursorDefaultsAndLimits()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeStandaloneDefaultsAsync(cancellationToken);

        // Act
        var defaults = await ReadPaginationConfigurationAsync(cancellationToken);

        // Assert
        var pagination = Assert.IsType<JsonObject>(defaults);
        Assert.Equal("cursor", (string?)pagination["defaultPaginationMethod"]);
        Assert.Equal(100, (int?)pagination["defaultPageSize"]);
        Assert.Equal(1000, (int?)pagination["maxPageSize"]);
        Assert.Equal(900, (int?)pagination["cursorTimeout"]);
    }

    [Fact]
    public async Task List_StandaloneDefaultsWithMoreUsersThanAPage_ReturnsOneHundredAndANextCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeStandaloneDefaultsAsync(cancellationToken);
        await CreateUsersAsync(
            cancellationToken,
            Enumerable
                .Range(0, 99)
                .Select(number => FormattableString.Invariant($"user-{number}"))
                .ToArray());

        // Act
        using var response = await SendAsync("Users", PaginationCaller, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await BodyAsync(response, cancellationToken);
        Assert.Equal(
            100,
            Assert
                .IsType<JsonNode>(page["Resources"], exactMatch: false)
                .AsArray()
                .Count);

        Assert.False(string.IsNullOrEmpty((string?)page["nextCursor"]));
    }

    [Fact]
    public async Task List_NoPaginationParametersWithAPageSizeOfOne_ReturnsOneResourceAndANextCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = await ArrangeStandaloneDefaultsAsync(cancellationToken);
        ApplyUniformTypeLimits(policy);

        // Act
        using var implicitPage = await SendAsync("Users", PaginationCaller, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, implicitPage.StatusCode);
        var page = await BodyAsync(implicitPage, cancellationToken);
        Assert.Single(
            Assert
                .IsType<JsonNode>(page["Resources"], exactMatch: false)
                .AsArray());

        Assert.False(string.IsNullOrEmpty((string?)page["nextCursor"]));
    }

    [Fact]
    public async Task List_CursorFromTheImplicitFirstPage_ReturnsTheOtherResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = await ArrangeStandaloneDefaultsAsync(cancellationToken);
        ApplyUniformTypeLimits(policy);
        using var implicitPage = await SendAsync("Users", PaginationCaller, cancellationToken);
        var page = await BodyAsync(implicitPage, cancellationToken);
        var first = Assert
            .IsType<JsonNode>(page["Resources"], exactMatch: false)
            .AsArray()
            .Single();

        var cursor = Assert
            .IsType<JsonNode>(page["nextCursor"], exactMatch: false)
            .GetValue<string>();

        // Act
        using var next = await SendAsync(
            "Users?cursor=" + Uri.EscapeDataString(cursor),
            PaginationCaller,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
        var second = Assert.Single(
            Assert
                .IsType<JsonNode>((await BodyAsync(next, cancellationToken))["Resources"], exactMatch: false)
                .AsArray());

        Assert.NotEqual(
            (string?)Assert
                .IsType<JsonNode>(first, exactMatch: false)["id"],
            (string?)Assert
                .IsType<JsonNode>(second, exactMatch: false)["id"]);
    }

    [Fact]
    public async Task List_SecondOffset_ReturnsTheResourceOfTheImplicitCursorContinuation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = await ArrangeStandaloneDefaultsAsync(cancellationToken);
        ApplyUniformTypeLimits(policy);
        using var implicitPage = await SendAsync("Users", PaginationCaller, cancellationToken);
        var cursor = Assert
            .IsType<JsonNode>((await BodyAsync(implicitPage, cancellationToken))["nextCursor"], exactMatch: false)
            .GetValue<string>();

        using var next = await SendAsync(
            "Users?cursor=" + Uri.EscapeDataString(cursor),
            PaginationCaller,
            cancellationToken);

        var second = Assert
            .IsType<JsonNode>((await BodyAsync(next, cancellationToken))["Resources"], exactMatch: false)
            .AsArray()
            .Single();

        // Act
        using var offset = await SendAsync("Users?startIndex=2", PaginationCaller, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, offset.StatusCode);
        Assert.Equal(
            (string?)Assert
                .IsType<JsonNode>(second, exactMatch: false)["id"],
            (string?)Assert
                .IsType<JsonNode>(
                    Assert.Single(
                        Assert
                            .IsType<JsonNode>(
                                (await BodyAsync(offset, cancellationToken))["Resources"],
                                exactMatch: false)
                            .AsArray()),
                    exactMatch: false)["id"]);
    }

    [Fact]
    public async Task ServiceProviderConfig_UniformTypeLimits_PublishesTheEffectiveValues()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = await ArrangeStandaloneDefaultsAsync(cancellationToken);
        ApplyUniformTypeLimits(policy);

        // Act
        var uniform = await ReadPaginationConfigurationAsync(cancellationToken);

        // Assert
        var pagination = Assert.IsType<JsonObject>(uniform);
        Assert.True((bool?)pagination["cursor"]);
        Assert.True((bool?)pagination["index"]);
        Assert.Equal("cursor", (string?)pagination["defaultPaginationMethod"]);
        Assert.Equal(1, (int?)pagination["defaultPageSize"]);
        Assert.Equal(1, (int?)pagination["maxPageSize"]);
        Assert.Equal(75, (int?)pagination["cursorTimeout"]);
    }

    [Fact]
    public async Task ServiceProviderConfig_DivergingTypeLimits_OmitsTheSizeAndTimeoutDetails()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = await ArrangeStandaloneDefaultsAsync(cancellationToken);
        ApplyUniformTypeLimits(policy);
        policy.GroupMaximumPageSize = 2;
        policy.GroupLifetime = TimeSpan.FromSeconds(30);

        // Act
        var diverging = await ReadPaginationConfigurationAsync(cancellationToken);

        // Assert
        var pagination = Assert.IsType<JsonObject>(diverging);
        Assert.Equal("cursor", (string?)pagination["defaultPaginationMethod"]);
        Assert.Null(pagination["maxPageSize"]);
        Assert.Null(pagination["defaultPageSize"]);
        Assert.Null(pagination["cursorTimeout"]);
    }

    [Fact]
    public async Task ServiceProviderConfig_DivergingTypeLimits_PublishesTheLargestLimitAsFilterMaximum()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = await ArrangeStandaloneDefaultsAsync(cancellationToken);
        ApplyUniformTypeLimits(policy);
        policy.GroupMaximumPageSize = 7;

        // Act
        using var response = await SendAsync("ServiceProviderConfig", PaginationCaller, cancellationToken);
        var configuration = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(7, (int?)configuration["filter"]?["maxResults"]);
    }

    [Fact]
    public async Task ServiceProviderConfig_HiddenMaxPageSizeField_OmitsOnlyThatField()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = await ArrangeStandaloneDefaultsAsync(cancellationToken);
        ApplyUniformTypeLimits(policy);
        policy.HiddenDiscoveryPath = "pagination.maxPageSize";

        // Act
        var hidden = await ReadPaginationConfigurationAsync(cancellationToken);

        // Assert
        var pagination = Assert.IsType<JsonObject>(hidden);
        Assert.Equal(1, (int?)pagination["defaultPageSize"]);
        Assert.Null(pagination["maxPageSize"]);
    }

    [Fact]
    public async Task ServiceProviderConfig_HiddenIndexField_OmitsThePaginationObject()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = await ArrangeStandaloneDefaultsAsync(cancellationToken);
        ApplyUniformTypeLimits(policy);
        policy.HiddenDiscoveryPath = "pagination.index";

        // Act
        var hidden = await ReadPaginationConfigurationAsync(cancellationToken);

        // Assert
        Assert.Null(hidden);
    }

    [Fact]
    public async Task ServiceProviderConfig_ServiceOptsOutOfPaginationDetails_PublishesOnlyTheMethods()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = await ArrangeStandaloneDefaultsAsync(cancellationToken);
        ApplyUniformTypeLimits(policy);
        policy.DiscoveryCapabilities = new ScimServiceCapabilities(
            [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Test bearer token.")],
            pagination: new ScimPaginationCapabilities(true, true, null, null, null, null));

        // Act
        var optOut = await ReadPaginationConfigurationAsync(cancellationToken);

        // Assert
        var pagination = Assert.IsType<JsonObject>(optOut);
        Assert.True((bool?)pagination["cursor"]);
        Assert.True((bool?)pagination["index"]);
        Assert.Equal(2, pagination.Count);
    }

    private async Task<FixturePolicies> ArrangeStandaloneDefaultsAsync(
        CancellationToken cancellationToken
    )
    {
        var policy = App.Services.GetRequiredService<FixturePolicies>();
        policy.DiscoveryCapabilities = new ScimServiceCapabilities(
            [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Test bearer token.")]);

        await CreateAsync("first", cancellationToken);
        await CreateAsync("second", cancellationToken);

        return policy;
    }

    private static void ApplyUniformTypeLimits(
        FixturePolicies policy
    )
    {
        policy.MaximumPageSize = 1;
        policy.UserLifetime = policy.GroupLifetime = TimeSpan.FromSeconds(75);
    }

    private async Task<JsonObject?> ReadPaginationConfigurationAsync(
        CancellationToken cancellationToken
    )
    {
        using var response = await SendAsync("ServiceProviderConfig", PaginationCaller, cancellationToken);
        response.EnsureSuccessStatusCode();

        return (await BodyAsync(response, cancellationToken))["pagination"]
            ?.AsObject();
    }
}
