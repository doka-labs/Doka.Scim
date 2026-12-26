namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimUnhandledFailureTests
{
    private const string Secret = "host-internal-7d41";

    [Theory]
    [InlineData("GET", "/Users")]
    [InlineData("GET", "/Users/a")]
    [InlineData("DELETE", "/Users/a")]
    [InlineData("POST", "/Users/.search")]
    public async Task Send_HostCodeThrowsAnUnexpectedException_Returns500WithAScimErrorWithoutItsDetail(
        string method,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            BeforeResolve = (_, _) => throw new InvalidOperationException(Secret),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(
            new HttpMethod(method),
            path,
            cancellationToken,
            path switch
            {
                "/Users/.search" => """{"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"]}""",
                _ => null,
            });

        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        using var error = JsonDocument.Parse(text);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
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
            "500",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        ScimTestExchange.AssertFailureDetail(
            "The request could not be completed.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(InvalidOperationException), text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Send_HostCodeThrowsAnUnexpectedException_LogsTheFailureWithItsException()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        var policy = new ScimProviderTestPolicy
        {
            Log = log,
            BeforeResolve = (_, _) => throw new InvalidOperationException(Secret),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        var entry = Assert.Single(log.Entries, entry => entry.EventId == 1601);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Contains("System.InvalidOperationException", entry.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GET", "Repeat the request.")]
    [InlineData("DELETE", "The outcome may be unknown: read the resource before repeating the request.")]
    public async Task Send_HostCodeThrows_AdvisesTheNextStepAndNamesTheLoggedCorrelationId(
        string method,
        string advice
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        var policy = new ScimProviderTestPolicy
        {
            Log = log,
            BeforeResolve = (_, _) => throw new InvalidOperationException(Secret),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(new HttpMethod(method), "/Users/a", cancellationToken);
        var error = await response.ReadJsonAsync(cancellationToken);

        // Assert
        var detail = Assert.IsType<string>(
            error
                .GetProperty("detail")
                .GetString());

        Assert.Contains(advice, detail, StringComparison.Ordinal);
        var correlation = detail[(detail.LastIndexOf(' ') + 1)..]
            .TrimEnd('.');

        var entry = Assert.Single(log.Entries, entry => entry.EventId == 1601);
        Assert.Contains(correlation, entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Send_HostCodeSucceeds_ReturnsItsAnswerWithoutAFailureLog()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        var policy = new ScimProviderTestPolicy { Log = log };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(log.Entries, entry => entry.EventId == 1601);
    }

    [Fact]
    public async Task PostBulk_HostCodeThrowsInOneOperation_ReportsA500ForItAndKeepsTheOtherResults()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        var policy = new ScimProviderTestPolicy
        {
            Log = log,
            BeforeResolve = (operation, _) => operation == ScimProvisioningOperation.Delete
                ? throw new InvalidOperationException(Secret)
                : Task.CompletedTask,
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        const string user = "urn:ietf:params:scim:schemas:core:2.0:User";

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Post,
            "/Bulk",
            cancellationToken,
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":["""
            + $$$"""{"method":"POST","path":"/Users","bulkId":"a","data":{"schemas":["{{{user}}}"],"userName":"a"}},"""
            + """{"method":"DELETE","path":"/Users/missing"},"""
            + $$$"""{"method":"POST","path":"/Users","bulkId":"b","data":{"schemas":["{{{user}}}"],"""
            + "\"userName\":\"b\"}}]}");

        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        using var body = JsonDocument.Parse(text);
        var operations = body.RootElement.GetProperty("Operations");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            ["201", "500", "201"],
            operations
                .EnumerateArray()
                .Select(result => result
                    .GetProperty("status")
                    .GetString())
                .ToArray());

        Assert.Equal(
            "The bulk resource operation could not be completed. Its outcome may be unknown: read the resource before "
            + "repeating the operation.",
            operations[1]
                .GetProperty("response")
                .GetProperty("detail")
                .GetString());

        Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
        Assert.Equal(2, await host.CountAsync<ScimUser>(cancellationToken));
        Assert.Contains(log.Entries, entry => entry is { EventId: 1602, Level: LogLevel.Error });
    }
}
