using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    [Theory]
    [InlineData("""{"method":"POST","path":"/Users","data":{}}""", "400")]
    [InlineData("""{"method":"POST","path":"/Users","bulkId":"bad"}""", "400")]
    [InlineData("""{"method":"PUT","path":"/Users/one"}""", "400")]
    [InlineData("""{"method":"PATCH","path":"/Users/one"}""", "400")]
    [InlineData("""{"method":"DELETE","path":"Users/one"}""", "400")]
    [InlineData("""{"method":"DELETE","path":"/Users/a b"}""", "400")]
    [InlineData("""{"method":"DELETE","path":"/Users/a[b]"}""", "400")]
    [InlineData("""{"method":"DELETE","path":"/Use%rs/one"}""", "400")]
    [InlineData("""{"method":"DELETE","path":"/Users/a%20b"}""", "404")]
    [InlineData("""{"method":"POST","path":"/Users/one","bulkId":"bad","data":{}}""", "404")]
    [InlineData("""{"method":"DELETE","path":"/Users"}""", "404")]
    [InlineData("""{"method":"DELETE","path":"/Users/absent","data":{"ignored":{"nested":1,"nested":2}}}""", "400")]
    public async Task PostBulk_MalformedOperation_ReportsItsErrorAndRunsTheIndependentCreate(
        string invalid,
        string status
    )
    {
        // Arrange
        const string valid = """
            {"method":"POST","path":"/Users","bulkId":"valid",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"survivor"}}
            """;

        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);

        // Act
        using var result = await host.PostAsync(invalid + "," + valid, cancellationToken);
        var parts = result.Operations;
        var error = parts[0]
            .GetProperty("response");

        var stored = await host.ReadAsync(
            (db, callbackCancellationToken) => db
                .Set<ScimUser>()
                .Select(user => user.UserName)
                .SingleAsync(callbackCancellationToken),
            cancellationToken);

        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(2, parts.GetArrayLength());
        Assert.Equal(status, Text(parts[0], "status"));
        Assert.Equal(status, Text(error, "status"));
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    error
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal("201", Text(parts[1], "status"));
        Assert.Equal("survivor", stored);
        Assert.Equal(1, journal);
    }

    [Theory]
    [InlineData("""{"method":"POST","path":42,"bulkId":"customer-17","data":{}}""")]
    [InlineData("""{"path":null,"bulkId":"customer-17","method":"POST","data":{}}""")]
    [InlineData("""{"method":"POST","bulkId":"customer-17","path":"/Users","PATH":"/Groups","data":{}}""")]
    public async Task PostBulk_InvalidPostWithAnUnambiguousBulkId_ReportsTheBulkIdWithoutALocation(
        string invalid
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);

        // Act
        using var result = await host.PostAsync(invalid, cancellationToken);
        var parts = result
            .Operations
            .EnumerateArray()
            .ToArray();

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        var part = Assert.Single(parts);
        Assert.Equal("400", Text(part, "status"));
        Assert.Equal("POST", Text(part, "method"));
        Assert.Equal("customer-17", Text(part, "bulkId"));
        Assert.False(part.TryGetProperty("location", out _));
    }

    [Theory]
    [InlineData("""{"method":"POST","path":42,"bulkId":"customer-17","data":{}}""")]
    [InlineData("""{"path":null,"bulkId":"customer-17","method":"POST","data":{}}""")]
    [InlineData("""{"method":"POST","bulkId":"customer-17","path":"/Users","PATH":"/Groups","data":{}}""")]
    public async Task PostBulk_CreateSharingTheBulkIdOfAnInvalidPost_Returns400InvalidSyntaxBeforeCommit(
        string invalid
    )
    {
        // Arrange
        const string valid = """
            {"method":"POST","path":"/Users","bulkId":"customer-17",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"uncommitted"}}
            """;

        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        using var alone = await host.ArrangeStatusesAsync(invalid, s_badRequestOnce, cancellationToken);

        // Act
        using var reply = await host.PostEnvelopeAsync(
            "Bulk",
            $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[{{valid}},{{invalid}}]}
            """,
            cancellationToken);

        var anyUsers = await host.AnyAsync<ScimUser>(cancellationToken);
        var anyJournal = await host.AnyAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Equal("400", Text(reply.Root, "status"));
        Assert.Equal("invalidSyntax", Text(reply.Root, "scimType"));
        Assert.False(anyUsers);
        Assert.False(anyJournal);
    }

    [Fact]
    public async Task PostBulk_DuplicateBulkIds_Returns400InvalidSyntaxBeforeEitherCreateCommits()
    {
        // Arrange
        const string request = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
             {"method":"POST","path":"/Users","bulkId":"same",
             "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"first"}},
             {"method":"POST","path":"/Users","bulkId":"same",
             "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"second"}}]}
            """;

        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);

        // Act
        using var reply = await host.PostEnvelopeAsync("Bulk", request, cancellationToken);
        var anyUsers = await host.AnyAsync<ScimUser>(cancellationToken);
        var anyJournal = await host.AnyAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Equal("400", Text(reply.Root, "status"));
        Assert.Equal("invalidSyntax", Text(reply.Root, "scimType"));
        Assert.False(anyUsers);
        Assert.False(anyJournal);
    }

    [Theory]
    [InlineData("""{"Operations":[{0}]}""")]
    [InlineData("""{"schemas":[],"Operations":[{0}]}""")]
    [InlineData("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkResponse"],"Operations":[{0}]}""")]
    [InlineData(
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest","urn:ietf:params:scim:api:"""
        + """messages:2.0:BulkRequest"],"Operations":[{0}]}""")]
    [InlineData("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"]}""")]
    [InlineData("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[]}""")]
    [InlineData("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":{0}}""")]
    public async Task PostBulk_EnvelopeWithoutTheBulkRequestSchemaOrANonemptyOperationsList_Returns400WithoutWriting(
        string envelope
    )
    {
        // Arrange
        const string create = """
            {"method":"POST","path":"/Users","bulkId":"one",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"uncommitted"}}
            """;

        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);

        // Act
        using var reply = await host.PostEnvelopeAsync(
            "Bulk",
            envelope.Replace("{0}", create, StringComparison.Ordinal),
            cancellationToken);

        var anyUsers = await host.AnyAsync<ScimUser>(cancellationToken);
        var anyJournal = await host.AnyAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        ScimTestExchange.AssertError(reply.Root, "400", "invalidSyntax", "The Bulk request or operation is invalid.");
        Assert.False(anyUsers);
        Assert.False(anyJournal);
    }

    [Theory]
    [InlineData("""{"path":"/Users/absent","data":{}}""")]
    [InlineData("""{"method":null,"path":"/Users/absent","data":{}}""")]
    [InlineData("""{"method":"GET","path":"/Users/absent","data":{}}""")]
    [InlineData("""{"method":"delete","path":"/Users/absent","data":{}}""")]
    [InlineData("""{"method":["DELETE"],"path":"/Users/absent","data":{}}""")]
    public async Task PostBulk_OperationWithoutASupportedMethod_Reports400InvalidSyntaxAndRunsTheIndependentCreate(
        string invalid
    )
    {
        // Arrange
        const string valid = """
            {"method":"POST","path":"/Users","bulkId":"valid",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"survivor"}}
            """;

        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);

        // Act
        using var result = await host.PostAsync(invalid + "," + valid, cancellationToken);
        var parts = result.Operations;
        var stored = await host.ReadAsync(
            (db, callbackCancellationToken) => db
                .Set<ScimUser>()
                .Select(user => user.UserName)
                .SingleAsync(callbackCancellationToken),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(2, parts.GetArrayLength());
        Assert.Equal("400", Text(parts[0], "status"));
        ScimTestExchange.AssertError(
            parts[0]
                .GetProperty("response"),
            "400",
            "invalidSyntax",
            "The Bulk request or operation is invalid.");

        Assert.Equal("201", Text(parts[1], "status"));
        Assert.Equal("survivor", stored);
    }

    [Fact]
    public async Task PostBulk_InvalidUnicodeNameInIgnoredDeleteData_Returns400InvalidSyntaxBeforeTheEarlierCreate()
    {
        // Arrange
        const string request = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
             {"method":"POST","path":"/Users","bulkId":"one",
             "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"first"}},
             {"method":"DELETE","path":"/Users/absent","data":{"\uDC00":1}}]}
            """;

        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);

        // Act
        using var reply = await host.PostEnvelopeAsync("Bulk", request, cancellationToken);
        var anyUsers = await host.AnyAsync<ScimUser>(cancellationToken);
        var anyJournal = await host.AnyAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Equal("400", Text(reply.Root, "status"));
        Assert.Equal("invalidSyntax", Text(reply.Root, "scimType"));
        Assert.False(anyUsers);
        Assert.False(anyJournal);
    }
}
