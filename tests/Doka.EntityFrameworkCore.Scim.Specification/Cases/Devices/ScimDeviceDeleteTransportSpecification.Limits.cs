namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceDeleteTransportSpecification<TServer>
{
    private const string Exhausted = "The configured SCIM operation time was exhausted.";

    [Theory]
    [DatabaseLines(ScimStallPoint.Connection, HttpStatusCode.ServiceUnavailable, Exhausted)]
    [DatabaseLines(ScimStallPoint.Command, HttpStatusCode.ServiceUnavailable, Exhausted)]
    [DatabaseLines(
        ScimStallPoint.CommandTimeout,
        HttpStatusCode.InternalServerError,
        "The resource operation could not be confirmed. The outcome may be unknown: ")]
    public async Task DeleteAsynchronously_DatabaseDoesNotAnswer_ReportsTheLimitAndKeepsTheDevice(
        int databaseLevel,
        int efLevel,
        ScimStallPoint point,
        HttpStatusCode expected,
        string detail
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var stall = new ScimRequestStall(point);
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DeleteLab.StartAsync(database, stall, cancellationToken);
        lab.UseCredential("shared");
        var id = await lab.CreateDeviceAsync("shared");
        stall.Begin("/Devices/");

        // Act
        using var response = await lab.QueueDeletionAsync(id);

        // Assert
        stall.End();
        Assert.Equal(expected, response.StatusCode);
        Assert.StartsWith(detail, await ReadDetailAsync(response, cancellationToken), StringComparison.Ordinal);
        Assert.Equal(["manual", "other-source", "shared"], await lab.ReadOwnersAsync(id));
    }

    [Theory]
    [DatabaseLines(ScimStallPoint.Connection, HttpStatusCode.ServiceUnavailable, Exhausted)]
    [DatabaseLines(ScimStallPoint.Command, HttpStatusCode.ServiceUnavailable, Exhausted)]
    [DatabaseLines(
        ScimStallPoint.CommandTimeout,
        HttpStatusCode.InternalServerError,
        "The request could not be completed. Repeat the request. ")]
    public async Task GetAsyncResult_DatabaseDoesNotAnswer_ReportsTheLimitInsteadOfAToken(
        int databaseLevel,
        int efLevel,
        ScimStallPoint point,
        HttpStatusCode expected,
        string detail
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var stall = new ScimRequestStall(point);
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await DeleteLab.StartAsync(database, stall, cancellationToken);
        lab.UseCredential("shared");
        stall.Begin("/AsyncResults/");

        // Act
        using var response = await lab.Client.GetAsync(
            new Uri(
                "AsyncResults/"
                + Guid
                    .NewGuid()
                    .ToString("N"),
                UriKind.Relative),
            cancellationToken);

        // Assert
        Assert.Equal(expected, response.StatusCode);
        Assert.StartsWith(detail, await ReadDetailAsync(response, cancellationToken), StringComparison.Ordinal);
    }

    private static async Task<string?> ReadDetailAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));

        return error
            .RootElement
            .GetProperty("detail")
            .GetString();
    }
}
