using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    /// <summary>A format with a Boolean field, a complex field and a converted field, for list filters.</summary>
    private static ScimRestChannelOptions ListChannel => new(
        "hr",
        new ScimRestResource(
            new ScimImportMap(
                ScimIdentityResourceTypes.User,
                [
                    new ScimImportField(["number"], new ScimFilterPath(null, "externalId", null)),
                    new ScimImportField(["login"], new ScimFilterPath(null, "userName", null)),
                    new ScimImportField(["enabled"], new ScimFilterPath(null, "active", null)),
                    new ScimImportField(["person"], new ScimFilterPath(null, "name", null)),
                    new ScimImportField(
                        ["role"],
                        new ScimFilterPath(null, "title", null),
                        value => JsonSerializer.SerializeToElement("role:" + value.GetString())),
                ]),
            ["number"],
            new ScimFilterPath(null, "externalId", null)),
        null);

    [Fact]
    public async Task List_WithoutParameters_ReturnsEveryRecordInTheOrderOfTheIds()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (login, number) in new[] { ("carol", "P-3"), ("alice", "P-1"), ("bob", "P-2") })
        {
            ids[number] = await host.CreateScimUserAsync(login, cancellationToken, $$""","externalId":"{{number}}" """);
        }

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal("application/json", answer.MediaType);
        Assert.Equal(
            ids
                .OrderBy(pair => pair.Value, StringComparer.Ordinal)
                .Select(pair => pair.Key)
                .ToArray(),
            Keys(answer));

        Assert.False(answer.Body.TryGetProperty("nextCursor", out _));
    }

    [Fact]
    public async Task List_EqualityOnAMappedField_ReturnsTheRecordsInTheCustomerFormat()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        await host.CreateScimUserAsync("bob", cancellationToken, ""","externalId":"P-2","displayName":"Bob" """);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users?display=Alice", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        var record = Assert.Single(
            answer
                .Body
                .GetProperty("records")
                .EnumerateArray());

        Assert.Equal(
            ("P-1", "alice", "Smith", "Sales"),
            (Text(record, "personnelNumber"), Text(record, "login"), Text(record.GetProperty("name"), "last"),
                Text(record, "department")));

        Assert.False(record.TryGetProperty("id", out _));
    }

    [Fact]
    public async Task List_TwoEqualities_ReturnsOnlyTheRecordsThatMatchBoth()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        await host.CreateScimUserAsync("bob", cancellationToken, ""","externalId":"P-2","displayName":"Alice" """);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users?display=Alice&login=bob", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(["P-2"], Keys(answer));
    }

    [Fact]
    public async Task List_EqualityOnACaseInsensitiveField_MatchesLikeAScimFilter()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users?login=ALICE", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(["P-1"], Keys(answer));
    }

    [Fact]
    public async Task List_EqualityOnAConvertedField_ComparesTheConvertedValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, channel: ListChannel);
        await host.CreateScimUserAsync("alice", cancellationToken, ""","externalId":"P-1","title":"role:lead" """);
        await host.CreateScimUserAsync("bob", cancellationToken, ""","externalId":"P-2","title":"lead" """);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users?role=lead", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(["P-1"], Keys(answer));
    }

    [Fact]
    public async Task List_EqualityOnABooleanField_ComparesTheBooleanValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, channel: ListChannel);
        await host.CreateScimUserAsync("alice", cancellationToken, ""","externalId":"P-1","active":true""");
        await host.CreateScimUserAsync("bob", cancellationToken, ""","externalId":"P-2","active":false""");

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users?enabled=false", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(["P-2"], Keys(answer));
    }

    [Theory]
    [InlineData("2000-01-01T00:00:00Z", 2)]
    [InlineData("9999-12-31T23:59:59Z", 0)]
    public async Task List_ModifiedSince_ReturnsTheRecordsModifiedAfterTheTime(
        string time,
        int expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        await host.CreateScimUserAsync("bob", cancellationToken, ""","externalId":"P-2" """);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Get,
            "/users?modifiedSince=" + Uri.EscapeDataString(time),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(
            expected,
            Keys(answer)
                .Length);
    }

    [Theory]
    [InlineData("", new[] { "P-3", "P-1", "P-2" })]
    [InlineData("&sortOrder=ascending", new[] { "P-3", "P-1", "P-2" })]
    [InlineData("&sortOrder=descending", new[] { "P-2", "P-1", "P-3" })]
    public async Task List_SortByAField_OrdersByTheStoredValue(
        string order,
        string[] expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        foreach (var (login, number) in new[] { ("bob", "P-1"), ("carol", "P-2"), ("alice", "P-3") })
        {
            await host.CreateScimUserAsync(login, cancellationToken, $$""","externalId":"{{number}}" """);
        }

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users?sortBy=login" + order, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(expected, Keys(answer));
    }

    [Fact]
    public async Task List_PageWithACount_ContinuesWithTheNextCursorUntilTheLastPage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        foreach (var (login, number) in new[] { ("bob", "P-2"), ("carol", "P-3"), ("alice", "P-1") })
        {
            await host.CreateScimUserAsync(login, cancellationToken, $$""","externalId":"{{number}}" """);
        }

        // Act
        List<string> keys = [];
        var cursor = string.Empty;
        var pages = 0;
        while (cursor is not null)
        {
            var answer = await host.SendAsync(
                HttpMethod.Get,
                "/users?sortBy=login&count=2&cursor=" + Uri.EscapeDataString(cursor),
                cancellationToken);

            Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
            keys.AddRange(Keys(answer));
            pages++;
            cursor = answer.Body.TryGetProperty("nextCursor", out var next)
                ? next.GetString()
                : null;
        }

        // Assert
        Assert.Equal(2, pages);
        Assert.Equal(["P-1", "P-2", "P-3"], keys);
    }

    [Fact]
    public async Task List_Groups_ReturnsTheMemberKeys()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        await host.SendAsync(
            HttpMethod.Put,
            "/groups/G-1",
            cancellationToken,
            """{"title":"Team","members":["P-1"]}""");

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/groups?title=Team", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        var record = Assert.Single(
            answer
                .Body
                .GetProperty("records")
                .EnumerateArray());

        Assert.Equal(
            ("G-1", "P-1"),
            (Text(record, "code"), record
                .GetProperty("members")[0]
                .GetString()));
    }

    [Fact]
    public async Task Head_List_ReturnsTheFieldsOfGetWithoutABody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var written = new ScimWrittenBody();
        var policy = new ScimProviderTestPolicy { EndpointConvention = written.Capture };
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var read = await host.SendAsync(HttpMethod.Get, "/users", cancellationToken);
        var before = written.Bytes;

        // Act
        var answer = await host.SendAsync(HttpMethod.Head, "/users", cancellationToken);

        // Assert
        Assert.NotEmpty(read.Text);
        Assert.Equal((read.Status, read.MediaType), (answer.Status, answer.MediaType));
        Assert.Equal(read.Headers["Content-Length"], answer.Headers["Content-Length"]);
        Assert.Equal(before, written.Bytes);
    }

    [Fact]
    public async Task Options_List_AnswersWithTheMethodsOfTheCollection()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Options, "/users", cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.NoContent, "GET, HEAD, OPTIONS"), (answer.Status, answer.Headers["Allow"]));
    }

    private static string[] Keys(
        ScimRestAnswer answer
    ) => answer
        .Body
        .GetProperty("records")
        .EnumerateArray()
        .Select(record => Text(record, "personnelNumber") ?? Text(record, "number") ?? string.Empty)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
