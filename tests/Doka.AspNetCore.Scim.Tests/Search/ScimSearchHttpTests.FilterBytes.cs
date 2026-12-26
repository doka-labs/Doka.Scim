using System.IO;
using System.Net.Sockets;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimSearchHttpTests
{
    private const int DefaultFilterBytes = 65536;
    private const string EnlargedFilterPrefix = "userName eq \"selected\" or id eq \"%41\U0001F600";

    [Theory]
    [InlineData(false, false, 65535)]
    [InlineData(false, false, 65536)]
    [InlineData(true, false, 65535)]
    [InlineData(true, false, 65536)]
    [InlineData(true, true, 65535)]
    [InlineData(true, true, 65536)]
    public async Task PostSearch_FilterWithinTheUtf8LimitAfterOuterDecoding_ReturnsTheMatch(
        bool multibyte,
        bool unescaped,
        int size
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateSelectedAndOtherAsync(cancellationToken);
        var filter = MeasuredFilter(multibyte, size);
        var requestBody = FilterSearchBody(filter, unescaped);

        // Act
        using var response = await PostSearchBodyAsync(requestBody, cancellationToken);

        // Assert
        Assert.Equal(size, Encoding.UTF8.GetByteCount(filter));
        Assert.Equal(unescaped, requestBody.Contains("\U0001F600", StringComparison.Ordinal));
        await AssertOnlySelectedMatchesAsync(response, cancellationToken);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PostSearch_FilterOneByteOverTheUtf8LimitAfterOuterDecoding_IsRejectedWithoutResults(
        bool multibyte,
        bool unescaped
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateSelectedAndOtherAsync(cancellationToken);
        var filter = MeasuredFilter(multibyte, DefaultFilterBytes + 1);
        var requestBody = FilterSearchBody(filter, unescaped);

        // Act
        using var response = await PostSearchBodyAsync(requestBody, cancellationToken);

        // Assert
        Assert.Equal(DefaultFilterBytes + 1, Encoding.UTF8.GetByteCount(filter));
        await AssertFilterLimitRejectionAsync(response, cancellationToken);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PostSearch_FilterOverTheDefaultUtf8LimitWithARaisedLimit_ReturnsTheMatch(
        bool multibyte,
        bool unescaped
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateSelectedAndOtherAsync(cancellationToken);
        var filter = MeasuredFilter(multibyte, DefaultFilterBytes + 1);
        var requestBody = FilterSearchBody(filter, unescaped);
        App.Services.GetRequiredService<FixturePolicies>()
            .FilterLimits = new ScimFilterLimits(maximumUtf8Bytes: DefaultFilterBytes + 1);

        // Act
        using var response = await PostSearchBodyAsync(requestBody, cancellationToken);

        // Assert
        await AssertOnlySelectedMatchesAsync(response, cancellationToken);
    }

    [Theory]
    [InlineData(false, 8000, 400, "UTF-8 bytes")]
    [InlineData(true, 8000, 400, "UTF-8 bytes")]
    [InlineData(false, 8001, 414, "request target")]
    [InlineData(true, 8001, 414, "request target")]
    public async Task Search_RequestTargetAroundTheRawLimit_ChecksTheRawTargetBeforeTheDecodedFilter(
        bool post,
        int bytes,
        int expectedStatus,
        string expectedDetail
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        App.Services.GetRequiredService<FixturePolicies>()
            .FilterLimits = new ScimFilterLimits(maximumUtf8Bytes: 16);

        var route = post
            ? "Users/.search?filter="
            : "Users?filter=";

        var path = route + new string('x', bytes - Encoding.ASCII.GetByteCount("/scim/" + route));
        var document = post
            ? new JsonObject { ["schemas"] = new JsonArray(SearchSchema) }
            : null;

        // Act
        using var response = await SendAsync(path, "alice", document, cancellationToken);

        // Assert
        Assert.Equal(expectedStatus, (int)response.StatusCode);
        var body = await BodyAsync(response, cancellationToken);
        Assert.False(body.ContainsKey("scimType"));
        Assert.Contains(expectedDetail, (string?)body["detail"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task RootSearch_IdentityReadableGroupWithASmallTargetLimit_ReturnsRequestUriTooLong()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeGroupTargetLimitAsync(groupReadable: true, cancellationToken);

        // Act
        using var response = await SendAsync("?startIndex=1&attributes=userName", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.RequestUriTooLong, response.StatusCode);
        var document = await BodyAsync(response, cancellationToken);
        Assert.False(document.ContainsKey("Resources"));
        Assert.Contains("request target", (string?)document["detail"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task RootSearch_GroupWithoutIdentityReadWithASmallTargetLimit_IgnoresTheGroupLimit()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeGroupTargetLimitAsync(groupReadable: false, cancellationToken);

        // Act
        using var response = await SendAsync("?startIndex=1&attributes=userName", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var document = await BodyAsync(response, cancellationToken);
        Assert.Equal(
            "visible",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert.Single(
                        Assert
                            .IsType<JsonNode>(document["Resources"], exactMatch: false)
                            .AsArray()),
                    exactMatch: false)["userName"]);
    }

    [Theory]
    [InlineData(65535)]
    [InlineData(65536)]
    public async Task Get_EnlargedTransportWithAFilterWithinTheDecodedLimit_ReturnsTheMatch(
        int size
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartEnlargedTransportHostAsync(cancellationToken);
        var target = EnlargedFilterTarget(size);

        // Act
        var (status, body) = await GetOverRawTcpAsync(
            Assert.IsType<Uri>(host.Client.BaseAddress, exactMatch: false),
            target,
            cancellationToken);

        // Assert
        Assert.InRange(target.Length, size + 1, 79000);
        Assert.Contains(" 200 ", status, StringComparison.Ordinal);
        Assert.Equal(1, (int?)body["totalResults"]);
        Assert.Equal(
            "selected",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert.Single(
                        Assert
                            .IsType<JsonNode>(body["Resources"], exactMatch: false)
                            .AsArray()),
                    exactMatch: false)["userName"]);
    }

    [Fact]
    public async Task Get_EnlargedTransportWithAFilterOverTheDecodedLimit_IsRejectedOnce()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartEnlargedTransportHostAsync(cancellationToken);
        var target = EnlargedFilterTarget(DefaultFilterBytes + 1);

        // Act
        var (status, body) = await GetOverRawTcpAsync(
            Assert.IsType<Uri>(host.Client.BaseAddress, exactMatch: false),
            target,
            cancellationToken);

        // Assert
        Assert.InRange(target.Length, DefaultFilterBytes + 2, 79000);
        Assert.Contains(" 400 ", status, StringComparison.Ordinal);
        Assert.False(body.ContainsKey("scimType"));
        Assert.Contains("65536", (string?)body["detail"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_HostTargetLimitRaised_AcceptsTheLongTarget()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = new ScimSearchHttpTests();
        await host.StartAsync(new SearchHostOptions { RequestLineBytes = 12000 }, cancellationToken);
        host.App.Services.GetRequiredService<FixturePolicies>()
            .RequestTargetBytes = null;

        await host.CreateSelectedAndOtherAsync(cancellationToken);
        var target = EnlargedFilterTarget(9000);

        // Act
        var (status, _) = await GetOverRawTcpAsync(
            Assert.IsType<Uri>(host.Client.BaseAddress, exactMatch: false),
            target,
            cancellationToken);

        // Assert
        Assert.InRange(target.Length, 9001, 12000);
        Assert.Contains(" 200 ", status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_GrantSetsALowerTargetLimitThanTheHost_Returns414()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = new ScimSearchHttpTests();
        await host.StartAsync(new SearchHostOptions { RequestLineBytes = 12000 }, cancellationToken);
        host.App.Services.GetRequiredService<FixturePolicies>()
            .RequestTargetBytes = 8000;

        await host.CreateSelectedAndOtherAsync(cancellationToken);
        var target = EnlargedFilterTarget(9000);

        // Act
        var (status, _) = await GetOverRawTcpAsync(
            Assert.IsType<Uri>(host.Client.BaseAddress, exactMatch: false),
            target,
            cancellationToken);

        // Assert
        Assert.InRange(target.Length, 9001, 12000);
        Assert.Contains(" 414 ", status, StringComparison.Ordinal);
    }

    private async Task CreateSelectedAndOtherAsync(
        CancellationToken cancellationToken
    )
    {
        await CreateAsync("selected", cancellationToken);
        await CreateAsync("other", cancellationToken);
    }

    private static string MeasuredFilter(
        bool multibyte,
        int size
    )
    {
        var prefix = new string('(', 32)
            + string.Join(" or ", Enumerable.Repeat("userName eq \"selected\"", 99))
            + " or id eq \"";

        var suffix = "\"" + new string(')', 32);
        var literal = multibyte
            ? $"\U0001F600e{(char)0x0301}%41\\u0041 "
            : "%41\\u0041 ";

        var fixedBytes = Encoding.UTF8.GetByteCount(prefix + literal + suffix);

        return prefix + literal + new string('x', size - fixedBytes) + suffix;
    }

    private static string FilterSearchBody(
        string filter,
        bool unescaped
    )
    {
        var escaped = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["filter"] = filter,
            ["startIndex"] = 1,
        }.ToJsonString();

        return unescaped
            ? escaped.Replace("\\uD83D\\uDE00", "\U0001F600", StringComparison.OrdinalIgnoreCase)
            : escaped;
    }

    private async Task<HttpResponseMessage> PostSearchBodyAsync(
        string requestBody,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("Users/.search", UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "alice");
        request.Content = new StringContent(requestBody, Encoding.UTF8, "application/scim+json");

        return await Client.SendAsync(request, cancellationToken);
    }

    private static async Task AssertOnlySelectedMatchesAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await BodyAsync(response, cancellationToken);
        Assert.Equal(1, (int?)body["totalResults"]);
        Assert.Equal(
            "selected",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert.Single(
                        Assert
                            .IsType<JsonNode>(body["Resources"], exactMatch: false)
                            .AsArray()),
                    exactMatch: false)["userName"]);
    }

    private static async Task AssertFilterLimitRejectionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await BodyAsync(response, cancellationToken);
        Assert.Contains("65536", (string?)body["detail"], StringComparison.Ordinal);
        Assert.False(body.ContainsKey("scimType"));
        Assert.DoesNotContain("selected", body.ToJsonString(), StringComparison.Ordinal);
    }

    private async Task ArrangeGroupTargetLimitAsync(
        bool groupReadable,
        CancellationToken cancellationToken
    )
    {
        await CreateAsync("visible", cancellationToken);
        var settings = App.Services.GetRequiredService<FixturePolicies>();
        settings.GroupRequestTargetBytes = 24;
        settings.DenyGroupIdentity = !groupReadable;
    }

    private static async Task<ScimSearchHttpTests> StartEnlargedTransportHostAsync(
        CancellationToken cancellationToken
    )
    {
        var host = new ScimSearchHttpTests();
        await host.StartAsync(new SearchHostOptions { RequestLineBytes = 80000 }, cancellationToken);
        host.App.Services.GetRequiredService<FixturePolicies>()
            .RequestTargetBytes = 79000;

        await host.CreateSelectedAndOtherAsync(cancellationToken);

        return host;
    }

    private static string EnlargedFilterTarget(
        int size
    )
    {
        var expression = EnlargedFilterPrefix
            + new string('x', size - Encoding.UTF8.GetByteCount(EnlargedFilterPrefix) - 1)
            + "\"";

        return "/scim/Users?startIndex=1&filter=" + Uri.EscapeDataString(expression);
    }

    private static async Task<(string? Status, JsonObject Body)> GetOverRawTcpAsync(
        Uri endpoint,
        string target,
        CancellationToken cancellationToken
    )
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(endpoint.Host, endpoint.Port, cancellationToken);
        await using var stream = tcp.GetStream();
        var message = "GET "
            + target
            + " HTTP/1.0\r\nHost: localhost\r\nAuthorization: Bearer alice\r\nConnection: close\r\n\r\n";

        await stream.WriteAsync(Encoding.ASCII.GetBytes(message), cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var status = await reader.ReadLineAsync(cancellationToken);
        while (await reader.ReadLineAsync(cancellationToken) is { Length: > 0 }) { }

        var body = Assert
            .IsType<JsonNode>(JsonNode.Parse(await reader.ReadToEndAsync(cancellationToken)), exactMatch: false)
            .AsObject();

        return (status, body);
    }
}
