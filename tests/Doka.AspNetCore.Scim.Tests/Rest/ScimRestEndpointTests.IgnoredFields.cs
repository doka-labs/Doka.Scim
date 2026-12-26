using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    private const string ForeignLocation = "https://other.example.test/records/1";

    private const string ScimAlicia =
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alicia"}""";

    public static TheoryData<string, string?, string?> RangeFields => new()
    {
        { "If-Range alone", null, "\"other\"" },
        { "Range with If-Range", "bytes=0-1", "\"other\"" },
        { "Range in bytes", "bytes=0-1", null },
        { "Range in an unknown unit", "records=0-1", null },
    };

    [Theory]
    [MemberData(nameof(RangeFields))]
    public async Task Get_RangeFields_ReturnTheWholeRecordWith200(
        string name,
        string? range,
        string? ifRange
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var whole = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Get,
            "/users/P-1",
            cancellationToken,
            headers: Fields(range, ifRange));

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, name);
        Assert.Equal(whole.Text, answer.Text);
        Assert.False(answer.Headers.ContainsKey("Content-Range"));
    }

    [Theory]
    [MemberData(nameof(RangeFields))]
    public async Task GetScim_RangeFields_ReturnTheWholeResourceWith200(
        string name,
        string? range,
        string? ifRange
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var whole = await host.ReadScimAsync("/Users/" + id, cancellationToken);

        // Act
        var (status, body) = await SendScimAsync(
            host,
            HttpMethod.Get,
            "/Users/" + id,
            null,
            Fields(range, ifRange),
            cancellationToken);

        // Assert
        Assert.True(status == HttpStatusCode.OK, name);
        Assert.Equal(whole.GetRawText(), body);
    }

    [Fact]
    public async Task Patch_WithRange_AppliesTheWholePatch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            Rename,
            headers: Fields("bytes=0-1", null));

        // Assert
        Assert.Equal((HttpStatusCode.OK, "Renamed"), (answer.Status, Text(answer.Body, "display")));
    }

    [Fact]
    public async Task PutScim_WithRange_ReplacesTheWholeUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var (status, _) = await SendScimAsync(
            host,
            HttpMethod.Put,
            "/Users/" + id,
            ScimAlicia,
            Fields("bytes=0-1", null),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("alicia", Text(await host.ReadScimAsync("/Users/" + id, cancellationToken), "userName"));
    }

    [Fact]
    public async Task Put_ForeignContentLocation_ChangesOnlyTheAddressedRecord()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Put,
            "/users/P-1",
            cancellationToken,
            """{"login":"alicia"}""",
            headers: new Dictionary<string, string> { ["Content-Location"] = ForeignLocation });

        // Assert
        Assert.Equal((HttpStatusCode.OK, "alicia"), (answer.Status, Text(answer.Body, "login")));
        Assert.DoesNotContain("other.example.test", answer.Text, StringComparison.Ordinal);
        Assert.Equal(1, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task PutScim_ForeignContentLocation_KeepsTheLocationOfTheAddressedUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var (status, body) = await SendScimAsync(
            host,
            HttpMethod.Put,
            "/Users/" + id,
            ScimAlicia,
            new Dictionary<string, string> { ["Content-Location"] = ForeignLocation },
            cancellationToken);

        // Assert
        using var user = JsonDocument.Parse(body);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.EndsWith(
            "/Users/" + id,
            Text(user.RootElement.GetProperty("meta"), "location"),
            StringComparison.Ordinal);

        Assert.DoesNotContain("other.example.test", body, StringComparison.Ordinal);
    }

    private static Dictionary<string, string> Fields(
        string? range,
        string? ifRange
    )
    {
        var fields = new Dictionary<string, string>();
        if (range is not null)
        {
            fields["Range"] = range;
        }

        if (ifRange is not null)
        {
            fields["If-Range"] = ifRange;
        }

        return fields;
    }

    private static async Task<(HttpStatusCode Status, string Body)> SendScimAsync(
        ScimRestTestHost host,
        HttpMethod method,
        string path,
        string? json,
        Dictionary<string, string> fields,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(
            method,
            new Uri(ScimProviderTestHost.BasePath + path, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "scim-client");
        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/scim+json");
        }

        foreach (var (name, value) in fields)
        {
            if (!request.Headers.TryAddWithoutValidation(name, value))
            {
                request.Content?.Headers.TryAddWithoutValidation(name, value);
            }
        }

        using var response = await host.Scim.Client.SendAsync(request, cancellationToken);

        return (response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken));
    }
}
