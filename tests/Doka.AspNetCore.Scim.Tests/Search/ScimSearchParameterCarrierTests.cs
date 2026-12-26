using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed class ScimSearchParameterCarrierTests
{
    private const string SearchSchema = "urn:ietf:params:scim:api:messages:2.0:SearchRequest";
    private const int ExceptionUse = 4017;

    [Theory]
    [InlineData("/Users?count=1&count=1")]
    [InlineData("/Users?startIndex=1&startIndex=1")]
    [InlineData("/Users?cursor=&cursor=")]
    [InlineData("/Users?filter=userName%20pr&filter=userName%20pr")]
    [InlineData("/Users?sortBy=userName&sortBy=userName")]
    [InlineData("/Users?sortOrder=ascending&sortOrder=ascending")]
    [InlineData("?filter=userName%20pr&filter=userName%20pr")]
    [InlineData("/Groups?count=2&count=3")]
    public async Task GetSearch_RepeatedSingleValuedParameter_Returns400WithoutScimTypeOrValues(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await host.CreateUserAsync("existing", cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, target, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertCarrierError(text, "Repeated single-valued query parameter.");
    }

    [Theory]
    [InlineData("/Users/.search?count=1", """ "count":1 """)]
    [InlineData("/Users/.search?startIndex=1", """ "startIndex":1 """)]
    [InlineData("/Users/.search?filter=userName%20pr", """ "filter":"userName pr" """)]
    [InlineData("/Users/.search?sortBy=userName", """ "sortBy":"userName" """)]
    [InlineData("/Users/.search?sortOrder=ascending", """ "sortOrder":"ascending" """)]
    [InlineData("/.search?count=1", """ "count":1 """)]
    [InlineData("/Users/.search?cursor=", """ "cursor":"" """)]
    [InlineData("/Users/.search?cursor=abc", """ "cursor":null """)]
    [InlineData("/Users/.search?attributes=userName", """ "attributes":["userName"] """)]
    [InlineData("/Users/.search?attributes=userName", """ "attributes":[] """)]
    [InlineData("/Users/.search?excludedAttributes=name", """ "excludedAttributes":["name"] """)]
    [InlineData("/Users/.search?excludedAttributes=name", """ "excludedAttributes":null """)]
    [InlineData("/Users/.search?count=1", """ "count":0 """)]
    [InlineData("/Users/.search?startIndex=1", """ "startIndex":0 """)]
    [InlineData("/Users/.search?filter=userName%20pr", """ "filter":"" """)]
    [InlineData("/Users/.search?filter=userName%20pr", """ "filter":null """)]
    [InlineData("/Users/.search?sortBy=userName", """ "sortBy":"" """)]
    public async Task PostSearch_SameFieldInTargetAndBody_Returns400WithoutScimTypeOrValues(
        string target,
        string member
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await host.CreateUserAsync("existing", cancellationToken);
        var body = $$"""{"schemas":["{{SearchSchema}}"],{{member.Trim()}}}""";

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, target, cancellationToken, body);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertCarrierError(text, "The same search field occurs in the URL and request body.");
    }

    [Fact]
    public async Task PostSearch_DifferentFieldsInTargetAndBody_ReturnsTheSearchResult()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await host.CreateUserAsync("existing", cancellationToken);
        const string body = $$"""{"schemas":["{{SearchSchema}}"],"filter":"userName eq \"existing\""}""";

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users/.search?count=5",
            cancellationToken,
            body);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(
            1,
            page
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task GetSearch_EncodedAmpersandInAValue_DoesNotStartASecondParameter()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await host.CreateUserAsync("a&count=1", cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22a%26count%3D1%22&count=5",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(
            1,
            page
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [InlineData("/Users?count=5&count=5")]
    [InlineData("/Users?count=5&count=%35")]
    public async Task GetSearch_HostAllowsIdenticalDuplicates_AcceptsTheSameDecodedValue(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithIdenticalDuplicatesAsync(cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(HttpMethod.Get, target, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(
            1,
            page
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [InlineData("/Users?count=5&count=6")]
    [InlineData("/Users?count=5&count=05")]
    [InlineData("/Users?count=5&count=%2535")]
    [InlineData("/Users?count=5&count=")]
    [InlineData("/Users?count=5&count")]
    [InlineData("/Users?startIndex=0&startIndex=-1")]
    [InlineData("/Users?sortOrder=ascending&sortOrder=Ascending")]
    [InlineData("/Users?filter=userName%20pr&filter=userName%20pr%20")]
    public async Task GetSearch_HostAllowsIdenticalDuplicates_RejectsADifferentDecodedValue(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithIdenticalDuplicatesAsync(cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, target, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertCarrierError(text, "Repeated single-valued query parameter.");
    }

    [Theory]
    [InlineData("/Users?count=x&count=x", null, "Expected an integer search value.")]
    [InlineData("/Users?count=&count=", null, "Expected an integer search value.")]
    [InlineData("/Users?startIndex=x&startIndex=x", null, "Expected an integer search value.")]
    [InlineData("/Users?filter=userName%20eq&filter=userName%20eq", "invalidFilter", "The search filter is invalid.")]
    public async Task GetSearch_HostAllowsIdenticalDuplicates_StillChecksTheMergedValue(
        string target,
        string? scimType,
        string detail
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithIdenticalDuplicatesAsync(cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, target, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertError(text, scimType, detail);
    }

    [Fact]
    public async Task GetSearch_PercentEncodedPercentInAFilter_IsDecodedOnlyOnce()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await host.CreateUserAsync("a&b", cancellationToken);
        await host.CreateUserAsync("a%26b", cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22a%2526b%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(
            "a%26b",
            Assert
                .Single(
                    page
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("userName")
                .GetString());
    }

    [Theory]
    [InlineData("/Users?count=%2535", null, "Expected an integer search value.")]
    [InlineData("/Users?startIndex=%2531", null, "Expected an integer search value.")]
    [InlineData("/Users?sortOrder=%2561scending", null, "The requested sort order is invalid.")]
    public async Task GetSearch_PercentEncodedPercentInAKnownParameter_IsNotDecodedTwice(
        string target,
        string? scimType,
        string detail
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await host.CreateUserAsync("existing", cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, target, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertError(text, scimType, detail);
    }

    [Theory]
    [InlineData("/Users/.search?attributes=userName", """ "excludedAttributes":["name"] """)]
    [InlineData("/Users/.search?excludedAttributes=name", """ "attributes":["userName"] """)]
    [InlineData("/.search?attributes=userName", """ "excludedAttributes":["name"] """)]
    public async Task PostSearch_ProjectionAndExclusionSplitAcrossTargetAndBody_Returns400InvalidValue(
        string target,
        string member
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await host.CreateUserAsync("existing", cancellationToken);
        var body = $$"""{"schemas":["{{SearchSchema}}"],{{member.Trim()}}}""";

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, target, cancellationToken, body);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertError(text, "invalidValue", "Conflicting attribute projections.");
    }

    [Theory]
    [InlineData("/Users/.search?cursor=abc", """ "startIndex":1 """)]
    [InlineData("/Users/.search?startIndex=1", """ "cursor":"abc" """)]
    [InlineData("/.search?cursor=abc", """ "startIndex":1 """)]
    public async Task PostSearch_CursorAndStartIndexSplitAcrossTargetAndBody_Returns400WithoutScimType(
        string target,
        string member
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await host.CreateUserAsync("existing", cancellationToken);
        var body = $$"""{"schemas":["{{SearchSchema}}"],{{member.Trim()}}}""";

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, target, cancellationToken, body);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertError(text, null, "Conflicting pagination selectors.");
    }

    [Theory]
    [InlineData(""" "count":null """)]
    [InlineData(""" "count":"1" """)]
    [InlineData(""" "count":1.5 """)]
    [InlineData(""" "count":[1] """)]
    public async Task PostSearch_MistypedBodyValueUnderBodyPrecedence_Returns400InsteadOfUsingTheUrlValue(
        string member
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithBodyPrecedenceAsync(cancellationToken);
        var body = $$"""{"schemas":["{{SearchSchema}}"],{{member.Trim()}}}""";

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, "/Users/.search?count=1", cancellationToken, body);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertError(text, null, "Expected an integer search value.");
    }

    [Theory]
    [InlineData(""" "count":0 """)]
    [InlineData(""" "count":-1 """)]
    public async Task PostSearch_BodyValueWithoutResourcesUnderBodyPrecedence_ReturnsNoResourceDespiteTheUrlValue(
        string member
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithBodyPrecedenceAsync(cancellationToken);
        var body = $$"""{"schemas":["{{SearchSchema}}"],{{member.Trim()}}}""";

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users/.search?count=1",
            cancellationToken,
            body);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(
            2,
            page
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(
            0,
            page
                .GetProperty("itemsPerPage")
                .GetInt32());

        Assert.Empty(
            page
                .GetProperty("Resources")
                .EnumerateArray());
    }

    [Fact]
    public async Task PostSearch_BodyWithoutTheFieldUnderBodyPrecedence_KeepsTheUrlValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithBodyPrecedenceAsync(cancellationToken);
        const string body = $$"""{"schemas":["{{SearchSchema}}"],"filter":"userName pr"}""";

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users/.search?count=1",
            cancellationToken,
            body);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(
            1,
            page
                .GetProperty("itemsPerPage")
                .GetInt32());

        Assert.Single(
            page
                .GetProperty("Resources")
                .EnumerateArray());
    }

    [Fact]
    public async Task PostSearch_FieldOutsideTheBodyPrecedenceFields_Returns400WithoutScimTypeOrValues()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithBodyPrecedenceAsync(cancellationToken);
        const string body = $$"""{"schemas":["{{SearchSchema}}"],"filter":"userName pr"}""";

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Post,
            "/Users/.search?filter=userName%20pr",
            cancellationToken,
            body);

        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertCarrierError(text, "The same search field occurs in the URL and request body.");
    }

    [Fact]
    public async Task GetSearch_IdenticalDuplicatesAreMerged_LogsTheUseWithoutValues()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        await using var host = await StartWithIdenticalDuplicatesAsync(cancellationToken, log);

        // Act
        var (getStatus, _) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?count=5&count=%35&filter=userName%20eq%20%22existing%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, getStatus);
        Assert.Equal(
            "A search used client exceptions of policy revision identical-duplicates: "
            + "merged identical URL parameters [count], body values taking precedence over URL values [].",
            Assert.Single(log.Entries, entry => entry.EventId == ExceptionUse)
                .Message);

        Assert.DoesNotContain(
            log.Entries,
            entry => entry.EventId == ExceptionUse && entry.Message.Contains("existing", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PostSearch_BodyValueReplacesTheUrlValue_LogsTheUseWithoutValues()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        await using var host = await StartWithBodyPrecedenceAsync(cancellationToken, log);
        const string body = $$"""{"schemas":["{{SearchSchema}}"],"count":2,"filter":"userName pr"}""";

        // Act
        var (postStatus, _) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users/.search?count=1",
            cancellationToken,
            body);

        // Assert
        Assert.Equal(HttpStatusCode.OK, postStatus);
        Assert.Equal(
            "A search used client exceptions of policy revision body-count: "
            + "merged identical URL parameters [], body values taking precedence over URL values [count].",
            Assert.Single(log.Entries, entry => entry.EventId == ExceptionUse)
                .Message);
    }

    [Theory]
    [InlineData("GET", "/Users?count=5", null)]
    [InlineData("POST", "/Users/.search", """ "count":2 """)]
    [InlineData("POST", "/Users/.search?count=1", """ "filter":"userName pr" """)]
    public async Task Search_NoExceptionIsNeeded_LogsNoUse(
        string method,
        string target,
        string? member
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        await using var host = await StartWithBodyPrecedenceAsync(cancellationToken, log);
        var body = member is null
            ? null
            : $$"""{"schemas":["{{SearchSchema}}"],{{member.Trim()}}}""";

        // Act
        var (status, _) = await host.AnswerAsync(new HttpMethod(method), target, cancellationToken, body);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain(log.Entries, entry => entry.EventId == ExceptionUse);
    }

    private static async Task<ScimProviderTestHost> StartWithBodyPrecedenceAsync(
        CancellationToken cancellationToken,
        ScimTestLog? log = null
    )
    {
        var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                Log = log,
                SearchGrant = new ScimSearchGrant(
                    null,
                    "body-count",
                    new ScimSearchOptions
                    {
                        BodyPrecedenceFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "count" },
                    }),
            },
            cancellationToken);

        await host.CreateUserAsync("first", cancellationToken);
        await host.CreateUserAsync("second", cancellationToken);

        return host;
    }

    private static async Task<ScimProviderTestHost> StartWithIdenticalDuplicatesAsync(
        CancellationToken cancellationToken,
        ScimTestLog? log = null
    )
    {
        var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                Log = log,
                SearchGrant = new ScimSearchGrant(
                    null,
                    "identical-duplicates",
                    new ScimSearchOptions { AllowIdenticalDuplicates = true }),
            },
            cancellationToken);

        await host.CreateUserAsync("existing", cancellationToken);

        return host;
    }

    private static void AssertError(
        string text,
        string? scimType,
        string detail
    )
    {
        using var error = JsonDocument.Parse(text);
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            Assert
                .Single(
                    error
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            "400",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            scimType,
            error.RootElement.TryGetProperty("scimType", out var type)
                ? type.GetString()
                : null);

        Assert.Equal(
            detail,
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("Resources", out _));
    }

    private static void AssertCarrierError(
        string text,
        string detail
    )
    {
        using var error = JsonDocument.Parse(text);
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            error
                .RootElement
                .GetProperty("schemas")[0]
                .GetString());

        Assert.Equal(
            "400",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.Equal(
            detail,
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.DoesNotContain("userName", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ascending", text, StringComparison.Ordinal);
        Assert.False(error.RootElement.TryGetProperty("Resources", out _));
    }
}
