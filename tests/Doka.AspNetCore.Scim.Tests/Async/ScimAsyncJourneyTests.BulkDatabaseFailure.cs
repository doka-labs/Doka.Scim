using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string AcceptanceInsert = "INSERT INTO \"Async_ScimAsyncOperations\"";

    [Theory]
    [InlineData("Bulk", "The Bulk request could not be confirmed.")]
    [InlineData("Users", "The resource operation could not be confirmed.")]
    public async Task AsyncAcceptance_DatabaseFailure_Returns500ScimErrorWithoutAcceptance(
        string target,
        string detail
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var failure = await StartWithDatabaseFailureAsync(cancellationToken);
        failure.Arm(
            (command, _) => command.CommandText.StartsWith(AcceptanceInsert, StringComparison.Ordinal),
            requestsOnly: true);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            target,
            new AsyncSend(AcceptanceBody(target)) { Async = true },
            cancellationToken);

        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        failure.Disarm();

        // Assert
        Assert.True(failure.Fired);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Txn"));
        using var error = JsonDocument.Parse(text);
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            error
                .RootElement
                .GetProperty("schemas")[0]
                .GetString());

        Assert.Equal(
            "500",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        ScimTestExchange.AssertFailureDetail(
            detail,
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.DoesNotContain("accepted-user", text, StringComparison.Ordinal);
        await using var scope = App.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            0,
            await context
                .Set<ScimUser>()
                .CountAsync(cancellationToken));
    }

    [Theory]
    [InlineData("Bulk")]
    [InlineData("Users")]
    public async Task AsyncAcceptance_WithoutDatabaseFailure_IsAccepted(
        string target
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        // Arrange
        var failure = await StartWithDatabaseFailureAsync(cancellationToken);
        failure.Arm((_, _) => false, requestsOnly: true);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            target,
            new AsyncSend(AcceptanceBody(target)) { Async = true },
            cancellationToken);

        // Assert
        Assert.False(failure.Fired);
        Assert.Contains(failure.Commands, command => command.StartsWith(AcceptanceInsert, StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.True(response.Headers.Contains("Set-Txn"));
    }

    [Fact]
    public async Task AsyncBulkAcceptance_DatabaseFailure_Returns500WithTheGrantedMethods()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var failure = await StartWithDatabaseFailureAsync(cancellationToken);
        failure.Arm(
            (command, _) => command.CommandText.StartsWith(AcceptanceInsert, StringComparison.Ordinal),
            requestsOnly: true);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(AcceptanceBody("Bulk")) { Async = true },
            cancellationToken);

        failure.Disarm();

        // Assert
        Assert.True(failure.Fired);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("OPTIONS,POST", string.Join(',', response.Content.Headers.Allow.Order(StringComparer.Ordinal)));
    }

    [Fact]
    public async Task AsyncBulkAcceptance_Accepted_AnswersWithTheGrantedMethods()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var failure = await StartWithDatabaseFailureAsync(cancellationToken);
        failure.Arm((_, _) => false, requestsOnly: true);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(AcceptanceBody("Bulk")) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("OPTIONS,POST", string.Join(',', response.Content.Headers.Allow.Order(StringComparer.Ordinal)));
    }

    private async Task<ScimDatabaseFailure> StartWithDatabaseFailureAsync(
        CancellationToken cancellationToken
    )
    {
        var failure = new ScimDatabaseFailure();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        Client.Dispose();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder =>
                {
                    builder.Services.ConfigureDbContext<Host>(options => options.AddInterceptors(failure));
                    builder.Services.AddSingleton(ScimDatabaseFailure.RequestMarker());
                },
            },
            cancellationToken);

        return failure;
    }

    private static string AcceptanceBody(
        string target
    ) => target == "Bulk"
        ? """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":["""
        + """{"method":"POST","path":"/Users","bulkId":"new","data":{"schemas":"""
        + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"accepted-user"}}]}"""
        : """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"accepted-user"}""";
}
