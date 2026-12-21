using System.Text.Json.Nodes;
using Doka.AspNetCore.Scim.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on search grants without an executable pagination method and on the only method a service enables.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InspectAsync_GroupsWithoutExecutablePagination_ReportsGroupsAndRootMissing(
        bool usableUsers
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        ArrangeWithoutExecutablePagination(usableUsers);

        // Act
        var rows = await InspectAsync(UsersAndGroups, cancellationToken);

        // Assert
        Assert.Equal(
            ScimFeatureState.MissingPrerequisite,
            Assert.Single(rows, row => row.Feature == "search.collection.Group")
                .State);

        Assert.Equal(
            ScimFeatureState.MissingPrerequisite,
            Assert.Single(rows, row => row.Feature == "search.root")
                .State);
    }

    [Theory]
    [InlineData(true, ScimFeatureState.Active)]
    [InlineData(false, ScimFeatureState.MissingPrerequisite)]
    public async Task InspectAsync_UsersWithOrWithoutCursorsAndNoServiceIndex_ReportsTheUserState(
        bool usableUsers,
        ScimFeatureState expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        ArrangeWithoutExecutablePagination(usableUsers);

        // Act
        var rows = await InspectAsync(UsersAndGroups, cancellationToken);

        // Assert
        Assert.Equal(
            expected,
            Assert.Single(rows, row => row.Feature == "search.collection.User")
                .State);
    }

    [Fact]
    public async Task ServiceProviderConfig_OnlyUsersWithCursors_PublishesCursorPaginationAndTheFilter()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        ArrangeWithoutExecutablePagination(true);

        // Act
        var discovery = await PageAsync("ServiceProviderConfig", "cap-time", cancellationToken);

        // Assert
        var paging = Assert.IsType<JsonObject>(discovery["pagination"]);
        Assert.True((bool?)paging["cursor"]);
        Assert.False((bool?)paging["index"]);
        Assert.Equal("cursor", (string?)paging["defaultPaginationMethod"]);
        Assert.True(paging.ContainsKey("maxPageSize"));
        Assert.True(paging.ContainsKey("cursorTimeout"));
        Assert.True((bool?)discovery["filter"]?["supported"]);
    }

    [Fact]
    public async Task ServiceProviderConfig_NoExecutablePagination_PublishesNeitherPaginationDetailsNorTheFilter()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        ArrangeWithoutExecutablePagination(false);

        // Act
        var discovery = await PageAsync("ServiceProviderConfig", "cap-time", cancellationToken);

        // Assert
        var paging = Assert.IsType<JsonObject>(discovery["pagination"]);
        Assert.False((bool?)paging["cursor"]);
        Assert.False((bool?)paging["index"]);
        Assert.Null((string?)paging["defaultPaginationMethod"]);
        Assert.False(paging.ContainsKey("maxPageSize"));
        Assert.False(paging.ContainsKey("cursorTimeout"));
        Assert.False((bool?)discovery["filter"]?["supported"]);
    }

    [Fact]
    public async Task List_UsersWithOnlyCursors_ReturnsTheVisibleUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateAsync("visible", cancellationToken);
        ArrangeWithoutExecutablePagination(true);

        // Act
        var reply = await ReplyAsync("Users", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Equal(
            "visible",
            (string?)Assert
                .Single(
                    reply
                        .Body["Resources"]
                        ?.AsArray()
                    ?? [])?["userName"]);
    }

    [Fact]
    public async Task List_UsersWithoutAnyExecutablePagination_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateAsync("visible", cancellationToken);
        ArrangeWithoutExecutablePagination(false);

        // Act
        var reply = await ReplyAsync("Users", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
    }

    [Theory]
    [InlineData(true, "Groups")]
    [InlineData(true, ".search")]
    [InlineData(false, "Groups")]
    [InlineData(false, ".search")]
    public async Task Search_GroupsOrRootWithoutExecutablePagination_Returns503NamingPaginationWithoutRetryAfter(
        bool usableUsers,
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateAsync("visible", cancellationToken);
        ArrangeWithoutExecutablePagination(usableUsers);

        // Act
        using var refused = await SendPaginationProbeAsync(target, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Null(refused.Headers.RetryAfter);
        var error = await BodyAsync(refused, cancellationToken);
        Assert.Equal("503", (string?)error["status"]);
        Assert.Contains("pagination", (string?)error["detail"], StringComparison.OrdinalIgnoreCase);
        Assert.False(error.ContainsKey("Resources"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task List_GroupsWithoutExecutablePagination_LogsTheGroupType(
        bool usableUsers
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = ArrangeWithoutExecutablePagination(usableUsers);

        // Act
        using var refused = await SendPaginationProbeAsync("Groups", cancellationToken);

        // Assert
        Assert.Contains("Group", log.Types);
    }

    [Fact]
    public async Task List_UsersWithoutAnyExecutablePagination_LogsTheUserType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = ArrangeWithoutExecutablePagination(false);

        // Act
        using var refused = await SendPaginationProbeAsync("Users", cancellationToken);

        // Assert
        Assert.Contains("User", log.Types);
    }

    [Fact]
    public async Task Search_UsersWithOnlyCursors_NeverLogTheUserType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateAsync("visible", cancellationToken);
        var log = ArrangeWithoutExecutablePagination(true);

        // Act
        // WHY: No request of the caller may report the user type, so the act covers every target it can search.
        foreach (var target in new[] { "Users", "Groups", ".search" })
        {
            using var response = await SendPaginationProbeAsync(target, cancellationToken);
        }

        // Assert
        Assert.DoesNotContain("User", log.Types);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InspectAsync_GroupGrantWithAnUnusableDefault_ReportsAMissingPrerequisiteWithARemedy(
        bool undefined
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        ArrangeUnusableGroupDefault(undefined);

        // Act
        var findings = await InspectAsync(
            new ScimResourceCatalog([ScimIdentityResourceTypes.Group]),
            cancellationToken);

        // Assert
        var collection = Assert.Single(findings, finding => finding.Feature == "search.collection.Group");
        Assert.Equal(ScimFeatureState.MissingPrerequisite, collection.State);
        Assert.NotNull(collection.Remedy);
        Assert.NotEmpty(collection.Remedy);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task List_GroupsWithAnUnusableGrantDefault_Returns503AsScimJson(
        bool undefined
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        ArrangeUnusableGroupDefault(undefined);

        // Act
        using var rejected = await SendAsync("Groups", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, rejected.StatusCode);
        Assert.Equal("application/scim+json", rejected.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task List_FirstPageUnderTheOnlyServiceMethod_LinksOnlyThatMethod(
        bool cursor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeOnlyServiceMethodAsync(cursor, cancellationToken);

        // Act
        var page = await PageAsync("Users?count=1", "cap-time", cancellationToken);

        // Assert
        Assert.Single(
            page["Resources"]
                ?.AsArray()
            ?? []);

        Assert.Equal(cursor, page.ContainsKey("nextCursor"));
        Assert.Equal(!cursor, page.ContainsKey("startIndex"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task List_SecondPageUnderTheOnlyServiceMethod_ReturnsTheOtherUser(
        bool cursor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeOnlyServiceMethodAsync(cursor, cancellationToken);
        var page = await PageAsync("Users?count=1", "cap-time", cancellationToken);
        var next = cursor
            ? "cursor=" + Uri.EscapeDataString(CursorOf(page, "nextCursor"))
            : "startIndex=2";

        // Act
        var second = await PageAsync("Users?count=1&" + next, "cap-time", cancellationToken);

        // Assert
        var firstId = (string?)(page["Resources"]
                    ?.AsArray()
                ?? [])
            .Single()?["id"];

        Assert.NotEqual(
            firstId,
            (string?)Assert
                .Single(
                    second["Resources"]
                        ?.AsArray()
                    ?? [])?["id"]);
    }

    [Theory]
    [InlineData(true, "Users?startIndex=1")]
    [InlineData(false, "Users?cursor=")]
    public async Task List_PageByTheMethodTheServiceDisables_IsRejected(
        bool cursor,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeOnlyServiceMethodAsync(cursor, cancellationToken);

        // Act
        var reply = await ReplyAsync(path, "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
    }

    [Theory]
    [InlineData(true, "cursor")]
    [InlineData(false, "index")]
    public async Task ServiceProviderConfig_OnlyOneServiceMethod_PublishesItAsTheOnlyAndDefaultMethod(
        bool cursor,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeOnlyServiceMethodAsync(cursor, cancellationToken);

        // Act
        var discovery = await PageAsync("ServiceProviderConfig", "cap-time", cancellationToken);

        // Assert
        var pagination = Assert.IsType<JsonObject>(discovery["pagination"]);
        Assert.Equal(cursor, (bool?)pagination["cursor"]);
        Assert.Equal(!cursor, (bool?)pagination["index"]);
        Assert.Equal(method, (string?)pagination["defaultPaginationMethod"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InspectAsync_GrantDefaultTheServiceDisables_ReportsTheDefaultAsMissingPrerequisite(
        bool cursor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeDisabledGrantDefaultAsync(cursor, cancellationToken);

        // Act
        var findings = await InspectAsync(new ScimResourceCatalog([ScimIdentityResourceTypes.User]), cancellationToken);

        // Assert
        var collection = Assert.Single(findings, finding => finding.Feature == "search.collection.User");
        Assert.Equal(ScimFeatureState.MissingPrerequisite, collection.State);
        Assert.Contains("default pagination method", collection.Reason, StringComparison.Ordinal);
        Assert.Contains("default method", collection.Remedy, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task List_GrantDefaultTheServiceDisables_Returns503WithoutScimTypeOrResources(
        bool cursor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeDisabledGrantDefaultAsync(cursor, cancellationToken);

        // Act
        using var refused = await SendAsync("Users?count=1", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Equal("application/scim+json", refused.Content.Headers.ContentType?.MediaType);
        var error = await BodyAsync(refused, cancellationToken);
        Assert.Equal("503", (string?)error["status"]);
        Assert.False(error.ContainsKey("scimType"));
        Assert.False(error.ContainsKey("Resources"));
    }

    [Theory]
    [InlineData(true, "Users?count=1&cursor=")]
    [InlineData(false, "Users?count=1&startIndex=1")]
    public async Task List_EnabledMethodSelectedUnderADisabledGrantDefault_Returns503(
        bool cursor,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeDisabledGrantDefaultAsync(cursor, cancellationToken);

        // Act
        var reply = await ReplyAsync(path, "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task List_GrantDefaultClearedAfterARefusal_ReturnsThePage(
        bool cursor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeDisabledGrantDefaultAsync(cursor, cancellationToken);
        await ReplyAsync("Users?count=1", "cap-time", cancellationToken);
        App.Services.GetRequiredService<FixturePolicies>()
            .GrantDefault = null;

        // Act
        var reply = await ReplyAsync("Users?count=1", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    /// <summary>
    /// Removes the service index and the group cursors, gives the users cursors only when they stay usable, and
    /// records the types logged as having no common pagination method.
    /// </summary>
    private PaginationDiagnostics ArrangeWithoutExecutablePagination(
        bool usableUsers
    )
    {
        var log = new PaginationDiagnostics();
        App
            .Services
            .GetRequiredService<ILoggerFactory>()
            .AddProvider(log);

        var settings = App.Services.GetRequiredService<FixturePolicies>();
        settings.ServiceIndex = false;
        settings.GroupHasCursor = false;
        settings.UserHasCursor = usableUsers;

        return log;
    }

    private Task<HttpResponseMessage> SendPaginationProbeAsync(
        string target,
        CancellationToken cancellationToken
    ) => SendAsync(
        target,
        "cap-time",
        target == ".search"
            ? new JsonObject { ["schemas"] = new JsonArray(SearchSchema) }
            : null,
        cancellationToken);

    /// <summary>Gives the group grant an undefined default or a cursor default while groups have no cursor.</summary>
    private void ArrangeUnusableGroupDefault(
        bool undefined
    )
    {
        var policy = App.Services.GetRequiredService<FixturePolicies>();
        policy.GrantDefault = undefined
            ? (ScimPaginationMethod)99
            : ScimPaginationMethod.Cursor;

        policy.GroupHasCursor = false;
    }

    /// <summary>Creates two users and lets the service enable only cursors or only the index.</summary>
    private async Task ArrangeOnlyServiceMethodAsync(
        bool cursor,
        CancellationToken cancellationToken
    )
    {
        await CreateUsersAsync(cancellationToken, "first", "second");
        var policy = App.Services.GetRequiredService<FixturePolicies>();
        policy.ServiceCursor = cursor;
        policy.ServiceIndex = !cursor;
    }

    /// <summary>Lets the service enable one method and the grant name the other as its default.</summary>
    private async Task ArrangeDisabledGrantDefaultAsync(
        bool cursor,
        CancellationToken cancellationToken
    )
    {
        await CreateAsync("first", cancellationToken);
        var policy = App.Services.GetRequiredService<FixturePolicies>();
        policy.ServiceCursor = cursor;
        policy.ServiceIndex = !cursor;
        policy.GrantDefault = cursor
            ? ScimPaginationMethod.Offset
            : ScimPaginationMethod.Cursor;
    }

    private sealed class PaginationDiagnostics : ILoggerProvider, ILogger
    {
        internal ConcurrentQueue<string> Types { get; } = new();

        public IDisposable? BeginScope<TState>(
            TState state
        )
            where TState : notnull => null;

        public bool IsEnabled(
            LogLevel logLevel
        ) => logLevel == LogLevel.Error;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            if (eventId.Id == 4012
                && state is IEnumerable<KeyValuePair<string, object?>> fields
                && fields.FirstOrDefault(field => field.Key == "ResourceType")
                    .Value is string name)
            {
                Types.Enqueue(name);
            }
        }

        public ILogger CreateLogger(
            string categoryName
        ) => this;

        public void Dispose() { }
    }
}
