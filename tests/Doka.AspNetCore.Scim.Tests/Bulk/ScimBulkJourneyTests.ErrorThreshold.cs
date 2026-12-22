namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string GroupThenUser = """
        {"method":"POST","path":"/Groups","bulkId":"g",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"group"}},
        {"method":"POST","path":"/Users","bulkId":"u","data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],
        "userName":"member"}}
        """;

    [Theory]
    [InlineData(false, "OPTIONS,POST")]
    [InlineData(true, "OPTIONS")]
    public async Task SendBulk_Options_Returns204WithTheGrantedMethods(
        bool disabled,
        string allowed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.BulkDisabled = disabled;
        using var request = new HttpRequestMessage(HttpMethod.Options, new Uri("Bulk", UriKind.Relative));

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(204, (int)response.StatusCode);
        Assert.Equal(allowed, string.Join(',', response.Content.Headers.Allow.Order(StringComparer.Ordinal)));

        Assert.Empty(body);
    }

    [Theory]
    [InlineData(false, "OPTIONS,POST")]
    [InlineData(true, "OPTIONS")]
    public async Task SendBulk_Delete_Returns405ErrorWithTheGrantedMethods(
        bool disabled,
        string allowed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.BulkDisabled = disabled;
        using var request = new HttpRequestMessage(HttpMethod.Delete, new Uri("Bulk", UriKind.Relative));

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);
        using var error = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(405, (int)response.StatusCode);
        Assert.Equal(allowed, string.Join(',', response.Content.Headers.Allow.Order(StringComparer.Ordinal)));

        Assert.Equal("405", Text(error.RootElement, "status"));
        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
    }

    [Theory]
    [InlineData(false, "UNKNOWN")]
    [InlineData(true, "POST")]
    public async Task SendBulk_MethodOutsideTheGrantedCapability_Returns501Error(
        bool disabled,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.BulkDisabled = disabled;
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri("Bulk", UriKind.Relative));

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);
        using var error = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(501, (int)response.StatusCode);
        Assert.Equal("501", Text(error.RootElement, "status"));
        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
    }

    [Theory]
    [InlineData("0", "201", 1)]
    [InlineData("1", "424", 0)]
    [InlineData("2147483648", "201", 1)]
    [InlineData("99999999999999999999999999999999999999", "201", 1)]
    public async Task PostBulk_FailOnErrorsThreshold_StopsOnlyWhenReachable(
        string threshold,
        string expected,
        int users
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var payload = $$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"failOnErrors":{{{threshold}}},
            "Operations":[
            {"method":"POST","path":"/Groups","bulkId":"denied",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"restricted"}},
            {"method":"POST","path":"/Users","bulkId":"allowed",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"permitted"}}]}
            """;

        // Act
        using var reply = await host.PostEnvelopeAsync("Bulk", payload, cancellationToken);
        var stored = await host.CountAsync<ScimUser>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.False(reply.Root.TryGetProperty("failOnErrors", out _));
        Assert.Equal(expected, Text(reply.Operations[1], "status"));
        Assert.Equal(users, stored);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostBulk_DatabaseRejectsTheGroupWithoutThreshold_ReportsThe500AndCreatesTheUser(
        bool atCommit
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowGroup = true;
        await host.ExecuteSqlAsync(RejectGroupSql(atCommit), cancellationToken);

        // Act
        using var reply = await host.PostAsync(GroupThenUser, null, cancellationToken);
        var anyGroups = await host.AnyAsync<ScimGroup>(cancellationToken);
        var userNames = await host.ReadAsync(
            (db, callbackCancellationToken) => db
                .Set<ScimUser>()
                .Select(user => user.UserName)
                .ToListAsync(callbackCancellationToken),
            cancellationToken);

        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var operations = reply.Operations;
        var failure = operations[0]
            .GetProperty("response");

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Equal("500", Text(operations[0], "status"));
        Assert.Equal("500", Text(failure, "status"));
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    failure
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.DoesNotContain("private-database-detail", failure.GetRawText(), StringComparison.Ordinal);
        Assert.Equal("201", Text(operations[1], "status"));
        Assert.False(anyGroups);
        Assert.Equal("member", Assert.Single(userNames));
        Assert.Equal(1, journal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostBulk_DatabaseRejectsTheGroupAtTheThreshold_ReportsThe500AndSkipsTheUser(
        bool atCommit
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowGroup = true;
        await host.ExecuteSqlAsync(RejectGroupSql(atCommit), cancellationToken);

        // Act
        using var reply = await host.PostAsync(GroupThenUser, 1, cancellationToken);
        var anyGroups = await host.AnyAsync<ScimGroup>(cancellationToken);
        var anyUsers = await host.AnyAsync<ScimUser>(cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var operations = reply.Operations;
        var failure = operations[0]
            .GetProperty("response");

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Equal("500", Text(operations[0], "status"));
        Assert.Equal("500", Text(failure, "status"));
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    failure
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.DoesNotContain("private-database-detail", failure.GetRawText(), StringComparison.Ordinal);
        Assert.Equal("424", Text(operations[1], "status"));
        Assert.False(anyGroups);
        Assert.False(anyUsers);
        Assert.Equal(0, journal);
    }

    private static string RejectGroupSql(
        bool atCommit
    ) => atCommit
        ? """
        CREATE TABLE BulkFaultParent (Id INTEGER PRIMARY KEY);
        CREATE TABLE BulkFaultChild (ParentId INTEGER REFERENCES BulkFaultParent(Id) DEFERRABLE INITIALLY DEFERRED);
        CREATE TRIGGER RejectGroup AFTER INSERT ON Bulk_ScimGroups
        BEGIN INSERT INTO BulkFaultChild VALUES (1); END;
        """
        : """
        CREATE TRIGGER RejectGroup BEFORE INSERT ON Bulk_ScimGroups
        BEGIN SELECT RAISE(ABORT, 'private-database-detail'); END;
        """;
}
