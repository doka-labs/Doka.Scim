using System.Text.Json.Nodes;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on the search capabilities and the cursor details the service publishes.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    private const long Second = TimeSpan.TicksPerSecond;
    private const long MaximumSeconds = int.MaxValue * Second;

    /// <summary>
    /// Gets user and group lifetimes that agree on whole seconds within an int, with the published value.
    /// </summary>
    public static TheoryData<long, long, int> PublishedLifetimes { get; } = new()
    {
        { 900 * Second, 900 * Second, 900 },
        { Second, Second, 1 },
        { MaximumSeconds, MaximumSeconds, int.MaxValue },
    };

    /// <summary>
    /// Gets user and group lifetimes that differ, have a fraction of a second or exceed an int of seconds.
    /// </summary>
    public static TheoryData<long, long> UnpublishedLifetimes { get; } = new()
    {
        { 1, 1 },
        { Second + 1, Second + 1 },
        { MaximumSeconds + 1, MaximumSeconds + 1 },
        { MaximumSeconds + Second, MaximumSeconds + Second },
        { DateTimeOffset.MaxValue.UtcTicks, DateTimeOffset.MaxValue.UtcTicks },
        { 2 * Second + 1, 2 * Second + 2 },
        { Second, 2 * Second },
    };

    [Theory]
    [InlineData("unfiltered", "filter", "userName pr", false)]
    [InlineData("unfiltered", "filter", "userName pr", true)]
    [InlineData("unsorted", "sortBy", "userName", false)]
    [InlineData("unsorted", "sortBy", "userName", true)]
    [InlineData("unsorted", "sortOrder", "descending", false)]
    [InlineData("unsorted", "sortOrder", "descending", true)]
    public async Task Search_ParameterOfADisabledCapability_Returns501WithoutScimType(
        string principal,
        string parameter,
        string value,
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var search = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            [parameter] = value,
        };

        // Act
        using var response = post
            ? await SendAsync("Users/.search", principal, search, cancellationToken)
            : await SendAsync("Users?" + parameter + "=" + Uri.EscapeDataString(value), principal, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, response.StatusCode);
        var error = await BodyAsync(response, cancellationToken);
        Assert.Equal("501", (string?)error["status"]);
        Assert.Null(error["scimType"]);
    }

    [Theory]
    [InlineData("unfiltered")]
    [InlineData("unsorted")]
    public async Task List_WithoutTheParametersOfADisabledCapability_ReturnsOk(
        string principal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var reply = await ReplyAsync("Users", principal, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Theory]
    [InlineData("cap-wire")]
    [InlineData("composite-cap-wire")]
    public async Task ServiceProviderConfig_FilterAndSortOptedOut_PublishesThemUnsupportedWithoutADefaultPageSize(
        string credential
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var doc = await PageAsync("ServiceProviderConfig", credential, cancellationToken);

        // Assert
        Assert.False((bool?)doc["filter"]?["supported"]);
        Assert.False((bool?)doc["sort"]?["supported"]);
        Assert.Null(doc["pagination"]?["defaultPageSize"]);
        Assert.Equal(1000, (int?)doc["filter"]?["maxResults"]);
    }

    [Theory]
    [InlineData("cap-wire", "Users?filter=userName%20pr")]
    [InlineData("cap-wire", "Users?sortBy=userName")]
    [InlineData("composite-cap-wire", "Users?filter=userName%20pr")]
    [InlineData("composite-cap-wire", "Users?sortBy=userName")]
    public async Task List_FilterOrSortOptedOut_Returns501(
        string credential,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var reply = await ReplyAsync(path, credential, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, reply.Status);
    }

    [Theory]
    [MemberData(nameof(PublishedLifetimes))]
    public async Task ServiceProviderConfig_UniformLifetimeInRepresentableWholeSeconds_PublishesItAsCursorTimeout(
        long user,
        long group,
        int expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var settings = App.Services.GetRequiredService<FixturePolicies>();
        settings.UserLifetime = TimeSpan.FromTicks(user);
        settings.GroupLifetime = TimeSpan.FromTicks(group);

        // Act
        var paging = await ReadCursorPaginationAsync(cancellationToken);

        // Assert
        Assert.True((bool?)paging["cursor"]);
        Assert.True((bool?)paging["index"]);
        Assert.Equal(expected, (int?)paging["cursorTimeout"]);
    }

    [Theory]
    [MemberData(nameof(UnpublishedLifetimes))]
    public async Task ServiceProviderConfig_LifetimeNotUniformOrNotInRepresentableWholeSeconds_OmitsTheCursorTimeout(
        long user,
        long group
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var settings = App.Services.GetRequiredService<FixturePolicies>();
        settings.UserLifetime = TimeSpan.FromTicks(user);
        settings.GroupLifetime = TimeSpan.FromTicks(group);

        // Act
        var paging = await ReadCursorPaginationAsync(cancellationToken);

        // Assert
        Assert.True((bool?)paging["cursor"]);
        Assert.True((bool?)paging["index"]);
        Assert.False(paging.ContainsKey("cursorTimeout"));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ServiceProviderConfig_TimeoutUnpublishedOrAGroupWithoutCursors_OmitsTheCursorTimeout(
        bool publish,
        bool groupCursor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var settings = App.Services.GetRequiredService<FixturePolicies>();
        settings.UserLifetime = settings.GroupLifetime = TimeSpan.FromMinutes(15);
        settings.PublishTimeout = publish;
        settings.GroupHasCursor = groupCursor;

        // Act
        var paging = await ReadCursorPaginationAsync(cancellationToken);

        // Assert
        Assert.True((bool?)paging["cursor"]);
        Assert.True((bool?)paging["index"]);
        Assert.False(paging.ContainsKey("cursorTimeout"));
    }

    private async Task<JsonObject> ReadCursorPaginationAsync(
        CancellationToken cancellationToken
    ) => (await PageAsync("ServiceProviderConfig", "cap-time", cancellationToken))["pagination"]
        ?.AsObject()
        ?? throw new InvalidOperationException("The configuration publishes no pagination.");
}
