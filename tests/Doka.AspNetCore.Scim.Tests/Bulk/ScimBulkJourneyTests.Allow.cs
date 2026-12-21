namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string OneUser = """
        {"method":"POST","path":"/Users","bulkId":"u",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"allowed"}}
        """;

    [Fact]
    public async Task PostBulk_Succeeds_ReportsTheGrantedMethods()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);

        // Act
        var (status, allow) = await SendBulkAsync(host, BulkBody(OneUser), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("OPTIONS,POST", allow);
    }

    [Fact]
    public async Task PostBulk_BulkIsDisabled_Returns501WithOnlyOptionsAllowed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.BulkDisabled = true;

        // Act
        var (status, allow) = await SendBulkAsync(host, BulkBody(OneUser), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, status);
        Assert.Equal("OPTIONS", allow);
    }

    [Fact]
    public async Task PostBulk_InsideATransactionOfTheHost_Returns500WithTheGrantedMethods()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var filter = new HostTransactionFilter(false);
        await using var host = await BulkHost.StartAsync(
            builder => builder.Services.AddSingleton<IStartupFilter>(filter),
            cancellationToken);

        filter.Enabled = true;

        // Act
        var (status, allow) = await SendBulkAsync(host, BulkBody(OneUser), cancellationToken);
        filter.Enabled = false;

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, status);
        Assert.Equal("OPTIONS,POST", allow);
    }

    [Fact]
    public async Task PostBulk_MalformedRequest_Returns400WithTheGrantedMethods()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);

        // Act
        var (status, allow) = await SendBulkAsync(host, "{\"schemas\":", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("OPTIONS,POST", allow);
    }

    [Fact]
    public async Task PostBulk_WithoutDiscoveryGrant_Returns404WithoutAllowedMethods()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.DiscoveryUnavailable = true;

        // Act
        var (status, allow) = await SendBulkAsync(host, BulkBody(OneUser), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Null(allow);
    }

    private static string BulkBody(
        string operations
    ) => "{\"schemas\":[\"urn:ietf:params:scim:api:messages:2.0:BulkRequest\"],\"Operations\":[" + operations + "]}";

    private static async Task<(HttpStatusCode Status, string? Allow)> SendBulkAsync(
        BulkHost host,
        string body,
        CancellationToken cancellationToken
    )
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/scim+json");
        using var response = await host.Client.PostAsync(new Uri("Bulk", UriKind.Relative), content, cancellationToken);

        var allow = response.Content.Headers.Allow.Count == 0
            ? null
            : string.Join(',', response.Content.Headers.Allow.Order(StringComparer.Ordinal));

        return (response.StatusCode, allow);
    }
}
