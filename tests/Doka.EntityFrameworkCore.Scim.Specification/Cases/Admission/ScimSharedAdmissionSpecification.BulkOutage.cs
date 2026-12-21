namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSharedAdmissionSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task PostBulk_PermitOfTheSecondOperationCannotBeObtained_GivesItA503AndKeepsTheOtherResults(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var outage = new ScimAdmissionOutage();
        await using var app = await StartHostAsync(database, outage, cancellationToken);
        using var client = Client(app);
        var coordinator = app.Services.GetRequiredService<EfScimAdmissionCoordinator<Context>>();

        // WHY: Every entry updates the state once when it takes its permit and once when it returns it. Reading
        // and preparing the request are entries 1 and 2, so the second operation takes its permit with update 7.
        outage.FailUpdate(7);

        // Act
        using var response = await PostBulkAsync(client, cancellationToken);
        using var reply = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        outage.End();
        var stored = await ResourceCountAsync(app, cancellationToken);
        var outstanding = await coordinator.GetOutstandingAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var operations = reply
            .RootElement
            .GetProperty("Operations")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(
            ["201", "503", "201"],
            operations
                .Select(operation => operation
                    .GetProperty("status")
                    .GetString())
                .ToArray());

        AssertError(
            operations[1]
                .GetProperty("response"),
            "503",
            Unavailable);

        // WHY: Each of the two created users is one resource row and one journal row.
        Assert.Equal(4, stored);
        Assert.Empty(outstanding);
    }

    [Theory]
    [DatabaseLines]
    public async Task PostBulk_SerialReservationCannotBeObtained_Returns503AndAppliesNothingUntilTheStoreRecovers(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var outage = new ScimAdmissionOutage();
        await using var app = await StartHostAsync(database, outage, cancellationToken, true);
        using var client = Client(app);
        var coordinator = app.Services.GetRequiredService<EfScimAdmissionCoordinator<Context>>();

        // Act
        outage.Begin();
        using var response = await PostBulkAsync(client, cancellationToken);
        using var error = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        outage.End();
        var stored = await ResourceCountAsync(app, cancellationToken);
        var outstanding = await coordinator.GetOutstandingAsync(cancellationToken);
        using var afterRecovery = await PostBulkAsync(client, cancellationToken);
        var storedAfterRecovery = await ResourceCountAsync(app, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        AssertError(error.RootElement, "503", Unavailable);
        Assert.Null(response.Headers.RetryAfter);
        Assert.Equal(0, stored);
        Assert.Empty(outstanding);
        Assert.Equal(HttpStatusCode.OK, afterRecovery.StatusCode);
        Assert.Equal(6, storedAfterRecovery);
    }

    private static Task<HttpResponseMessage> PostBulkAsync(
        HttpClient client,
        CancellationToken cancellationToken
    ) => client.PostAsync(
        "Bulk",
        new StringContent(
            $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],
             "Operations":[{{CreateUser("one")}},{{CreateUser("two")}},{{CreateUser("three")}}]}
            """,
            Encoding.UTF8,
            "application/scim+json"),
        cancellationToken);

    private static string CreateUser(
        string name
    ) => $$$"""
        {"method":"POST","path":"/Users","bulkId":"{{{name}}}",
         "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],
         "userName":"{{{name}}}-{{{Guid.NewGuid():N}}}"}}
        """;
}
