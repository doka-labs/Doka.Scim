namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on how object field restrictions, provider faults, grant revocations and the result ceiling withhold results.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    [Fact]
    public async Task List_ResourceWithARestrictedObjectField_CountsItButOmitsTheField()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeRestrictedObjectFieldAsync(cancellationToken);

        // Act
        var first = await PageAsync("Users?sortBy=userName&count=1", "objectfields", cancellationToken);

        // Assert
        Assert.Equal(2, (int?)first["totalResults"]);
        Assert.Null(first["Resources"]?[0]?["displayName"]);
    }

    [Fact]
    public async Task Get_ResourceWithARestrictedObjectField_SendsTheVersionOfTheRestrictedRepresentation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var fields = await ArrangeRestrictedObjectFieldAsync(cancellationToken);
        var first = await PageAsync("Users?sortBy=userName&count=1", "objectfields", cancellationToken);

        // Act
        using var direct = await SendAsync("Users/" + fields.Hidden, "objectfields", cancellationToken);

        // Assert
        Assert.Equal((string?)first["Resources"]?[0]?["meta"]?["version"], direct.Headers.ETag?.ToString());
    }

    [Theory]
    [InlineData("displayName eq \"secret\"", "userName", 0)]
    [InlineData("not (displayName eq \"secret\")", "userName", 1)]
    [InlineData(null, "displayName", 1)]
    public async Task PostSearch_FilterOrSortOnARestrictedObjectField_CountsOnlyResourcesWithTheReadableField(
        string? expression,
        string sort,
        int total
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeRestrictedObjectFieldAsync(cancellationToken);

        // Act
        var page = await ObjectFieldSearchAsync(expression, sort, cancellationToken);

        // Assert
        Assert.Equal(total, (int?)page["totalResults"]);
    }

    [Fact]
    public async Task PostSearch_NegatedFilterOnARestrictedObjectField_ReturnsOnlyTheReadableResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var fields = await ArrangeRestrictedObjectFieldAsync(cancellationToken);

        // Act
        var page = await ObjectFieldSearchAsync("not (displayName eq \"secret\")", "userName", cancellationToken);

        // Assert
        Assert.Equal(fields.Visible, (string?)page["Resources"]?[0]?["id"]);
    }

    [Fact]
    public async Task PostSearch_FilterOnTheRestrictedVersion_FindsTheRestrictedResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var fields = await ArrangeRestrictedObjectFieldAsync(cancellationToken);
        var first = await PageAsync("Users?sortBy=userName&count=1", "objectfields", cancellationToken);
        var restrictedTag = (string?)first["Resources"]?[0]?["meta"]?["version"];

        // Act
        var page = await ObjectFieldSearchAsync(
            "meta.version eq " + JsonSerializer.Serialize(restrictedTag),
            "meta.version",
            cancellationToken);

        // Assert
        Assert.Equal(fields.Hidden, (string?)page["Resources"]?[0]?["id"]);
    }

    [Fact]
    public async Task List_ContinuationAfterTheObjectFieldRestrictionWasLifted_IsRejectedAsInvalidCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeRestrictedObjectFieldAsync(cancellationToken);
        var next = CursorOf(
            await PageAsync("Users?sortBy=userName&count=1", "objectfields", cancellationToken),
            "nextCursor");

        App
            .Services
            .GetRequiredService<FixturePolicies>()
            .Restricted
            .Clear();

        // Act
        var reply = await ReplyAsync("Users?sortBy=userName&count=1&cursor=" + next, "objectfields", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Equal("invalidCursor", reply.ScimType);
    }

    [Fact]
    public async Task List_ContinuationAfterTheObjectFieldRestrictionWasLiftedAndRestored_IsRejected()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var fields = await ArrangeRestrictedObjectFieldAsync(cancellationToken);
        var next = CursorOf(
            await PageAsync("Users?sortBy=userName&count=1", "objectfields", cancellationToken),
            "nextCursor");

        var policy = App.Services.GetRequiredService<FixturePolicies>();
        policy.Restricted.Clear();
        await ReplyAsync("Users?sortBy=userName&count=1&cursor=" + next, "objectfields", cancellationToken);
        policy.Restricted.Add(fields.Hidden);

        // Act
        var reply = await ReplyAsync("Users?sortBy=userName&count=1&cursor=" + next, "objectfields", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
    }

    [Theory]
    [InlineData("duplicate-id", "Users?count=2")]
    [InlineData("duplicate-id", "Users?startIndex=1&count=2")]
    [InlineData("duplicate-id", ".search")]
    [InlineData("empty-id", "Users?count=1")]
    [InlineData("missing-row-id", "Users?count=1")]
    [InlineData("reserved-id", "Users?count=1")]
    [InlineData("parent-segment-id", "Users?startIndex=1&count=1")]
    [InlineData("backslash-id", ".search")]
    public async Task Search_ProviderPageWithAnInvalidIdentity_Returns503WithoutPageCountOrLinks(
        string fault,
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeFaultyProviderAsync(fault, cancellationToken);

        // Act
        using var result = await SendAsync(target, "snapshot", FaultSearchBody(fault, target), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, result.StatusCode);
        var error = await BodyAsync(result, cancellationToken);
        Assert.Null(error["Resources"]);
        Assert.Null(error["totalResults"]);
        Assert.Null(error["nextCursor"]);
        Assert.Null(error["previousCursor"]);
    }

    [Theory]
    [InlineData("Users?count=2")]
    [InlineData("Users?startIndex=1&count=2")]
    [InlineData(".search")]
    public async Task Search_ProviderPageWithADuplicateResource_NamesTheDuplicate(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeFaultyProviderAsync("duplicate-id", cancellationToken);

        // Act
        using var result = await SendAsync(
            target,
            "snapshot",
            FaultSearchBody("duplicate-id", target),
            cancellationToken);

        // Assert
        Assert.Equal(
            "The search provider returned a duplicate resource.",
            (string?)(await BodyAsync(result, cancellationToken))["detail"]);
    }

    [Theory]
    [InlineData("overfull")]
    [InlineData("negative")]
    [InlineData("wrong-count")]
    [InlineData("missing-next")]
    [InlineData("unexpected-next")]
    [InlineData("unauthorized-estimate")]
    [InlineData("invalid-certificate")]
    [InlineData("invalid-created")]
    [InlineData("invalid-profile-url")]
    [InlineData("different-type")]
    [InlineData("ambiguous-snapshot-id")]
    [InlineData("different-base-schema")]
    [InlineData("additional-unregistered-schema")]
    public async Task List_InconsistentProviderPage_Returns503WithoutResources(
        string fault
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeFaultyProviderAsync(fault, cancellationToken);

        // Act
        var reply = await ReplyAsync("Users?count=1", "snapshot", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
        Assert.Null(reply.Body["Resources"]);
    }

    [Theory]
    [InlineData("Users?count=1")]
    [InlineData("Users?count=1&startIndex=1")]
    [InlineData("Users?count=0&startIndex=1")]
    public async Task List_SearchGrantRevokedDuringTheSearch_Returns503WithoutPageCountOrLink(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateAsync("one", cancellationToken);
        App.Services.GetRequiredService<FixturePolicies>()
            .View = new InvalidResultFixture(App.Services.GetRequiredService<IServiceScopeFactory>(), "revoke");

        // Act
        var reply = await ReplyAsync(target, "snapshot", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
        Assert.Null(reply.Body["Resources"]);
        Assert.Null(reply.Body["totalResults"]);
        Assert.Null(reply.Body["nextCursor"]);
    }

    [Fact]
    public async Task List_ManagerDisplayRevokedDuringACountOnlySearch_Returns503WithoutPageCountOrLink()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeFaultyProviderAsync("revoke-manager", cancellationToken);
        App.Services.GetRequiredService<FixturePolicies>()
            .ManagerTargets = new ScimManagerDisplayTargets(null);

        var path = "Users?startIndex=1&count=0&filter="
            + Uri.EscapeDataString(ScimIdentitySchemas.EnterpriseUser.Id + ":manager.displayName pr");

        // Act
        var reply = await ReplyAsync(path, "snapshot", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
        Assert.Null(reply.Body["Resources"]);
        Assert.Null(reply.Body["totalResults"]);
        Assert.Null(reply.Body["nextCursor"]);
    }

    [Fact]
    public async Task List_ManagerDisplayRevokedDuringAContinuation_IsRejectedAsInvalidCursorWithoutPageCountOrLink()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeFaultyProviderAsync("revoke-manager-on-continuation", cancellationToken);
        App.Services.GetRequiredService<FixturePolicies>()
            .ManagerTargets = new ScimManagerDisplayTargets(null);

        var cursor = CursorOf(await PageAsync("Users?count=1", "snapshot", cancellationToken), "nextCursor");

        // Act
        var reply = await ReplyAsync("Users?count=1&cursor=" + cursor, "snapshot", cancellationToken);

        // Assert
        AssertWithheldContinuation(reply);
    }

    [Fact]
    public async Task List_FieldPolicyChangedDuringAContinuation_IsRejectedAsInvalidCursorWithoutPageCountOrLink()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeFaultyProviderAsync("change-fields-on-continuation", cancellationToken);
        var cursor = CursorOf(await PageAsync("Users?count=1", "snapshot", cancellationToken), "nextCursor");

        // Act
        var reply = await ReplyAsync("Users?count=1&cursor=" + cursor, "snapshot", cancellationToken);

        // Assert
        AssertWithheldContinuation(reply);
    }

    [Fact]
    public async Task List_OffsetPageOfAResultOverTheCeiling_IsRejectedAsTooMany()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "a", "b");

        // Act
        var reply = await ReplyAsync("Users?startIndex=2&count=1", "bounded", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Equal("tooMany", reply.ScimType);
    }

    [Fact]
    public async Task List_CountOnlyOfAResultOverTheCeiling_IsRejected()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "a", "b");

        // Act
        var reply = await ReplyAsync("Users?count=0", "bounded", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Equal("tooMany", reply.ScimType);
    }

    [Fact]
    public async Task List_FilteredResultWithinTheCeiling_ReturnsTheMatch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "a", "b");

        // Act
        var page = await PageAsync("Users?filter=userName%20eq%20%22a%22&count=1", "bounded", cancellationToken);

        // Assert
        Assert.Equal(1, (int?)page["totalResults"]);
    }

    private static void AssertWithheldContinuation(
        SearchReply reply
    )
    {
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Equal("invalidCursor", reply.ScimType);
        Assert.Null(reply.Body["Resources"]);
        Assert.Null(reply.Body["totalResults"]);
        Assert.Null(reply.Body["nextCursor"]);
    }

    private static JsonObject? FaultSearchBody(
        string fault,
        string target
    ) => target == ".search"
        ? new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["count"] = fault == "duplicate-id"
                ? 2
                : 1,
        }
        : null;

    /// <summary>Creates two users and lets the search provider inject the fault into its pages.</summary>
    private async Task ArrangeFaultyProviderAsync(
        string fault,
        CancellationToken cancellationToken
    )
    {
        await CreateUsersAsync(cancellationToken, "one", "two");
        App.Services.GetRequiredService<FixturePolicies>()
            .View = new InvalidResultFixture(App.Services.GetRequiredService<IServiceScopeFactory>(), fault);
    }

    /// <summary>
    /// Creates the user a with the secret display name and the user b with a public one, and restricts the object
    /// fields of a.
    /// </summary>
    private async Task<ObjectFields> ArrangeRestrictedObjectFieldAsync(
        CancellationToken cancellationToken
    )
    {
        var hidden = await AddLabeledAsync("a", "secret", cancellationToken);
        var visible = await AddLabeledAsync("b", "public", cancellationToken);
        var policy = App.Services.GetRequiredService<FixturePolicies>();
        policy.Restricted.Add(hidden);
        policy.ManagerTargets = new ScimManagerDisplayTargets([visible]);

        return new ObjectFields(hidden, visible);
    }

    private async Task<string> AddLabeledAsync(
        string login,
        string label,
        CancellationToken cancellationToken
    )
    {
        using var added = await SendAsync(
            "Users",
            "all",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
                ["userName"] = login,
                ["displayName"] = label,
            },
            cancellationToken);

        added.EnsureSuccessStatusCode();

        return (string?)(await BodyAsync(added, cancellationToken))["id"]
            ?? throw new InvalidOperationException("The user has no id.");
    }

    private async Task<JsonObject> ObjectFieldSearchAsync(
        string? expression,
        string sort,
        CancellationToken cancellationToken
    )
    {
        var body = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["sortBy"] = sort,
        };

        if (expression is not null)
        {
            body["filter"] = expression;
        }

        using var response = await SendAsync("Users/.search", "objectfields", body, cancellationToken);
        response.EnsureSuccessStatusCode();

        return await BodyAsync(response, cancellationToken);
    }

    /// <summary>The user whose object fields are restricted and the user whose fields stay readable.</summary>
    private sealed record ObjectFields(
        string Hidden,
        string Visible
    );
}
