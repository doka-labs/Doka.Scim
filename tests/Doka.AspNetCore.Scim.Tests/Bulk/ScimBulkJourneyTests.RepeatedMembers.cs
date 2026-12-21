namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string RepeatedMembers = "An object contains repeated member names.";
    private const string RepeatedBulkSchema = "urn:ietf:params:scim:api:messages:2.0:BulkRequest";

    private const string RepeatedSurvivor = """
        {"method":"POST","path":"/Users","bulkId":"valid",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"survivor"}}
        """;

    [Theory]
    [InlineData(""" "schemas":["{0}"],"schemas":["{0}"],"Operations":[{1}] """)]
    [InlineData(""" "schemas":["{0}"],"{2}":["{0}"],"Operations":[{1}] """)]
    [InlineData(""" "schemas":["{0}"],"Operations":[{1}],"Operations":[] """)]
    [InlineData(""" "schemas":["{0}"],"Operations":[{1}],"operations":[] """)]
    [InlineData(""" "schemas":["{0}"],"failOnErrors":1,"failOnErrors":1,"Operations":[{1}] """)]
    [InlineData(""" "schemas":["{0}"],"unknown":1,"unknown":2,"Operations":[{1}] """)]
    public async Task PostBulk_EnvelopeRepeatsAMemberName_Returns400WithoutScimTypeBeforeAnyOperationRuns(
        string members
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var envelope = "{"
            + members
                .Trim()
                .Replace("{0}", RepeatedBulkSchema, StringComparison.Ordinal)
                .Replace("{1}", RepeatedSurvivor.Trim(), StringComparison.Ordinal)
                .Replace("{2}", @"\u0073chemas", StringComparison.Ordinal)
            + "}";

        // Act
        using var reply = await host.PostEnvelopeAsync("Bulk", envelope, cancellationToken);
        var anyUsers = await host.AnyAsync<ScimUser>(cancellationToken);
        var anyJournal = await host.AnyAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        AssertRepeatedMembers(reply.Root);
        Assert.False(reply.Root.TryGetProperty("Operations", out _));
        Assert.False(anyUsers);
        Assert.False(anyJournal);
    }

    [Theory]
    [InlineData("""{"method":"POST","method":"POST","path":"/Users","bulkId":"bad","data":{0}}""")]
    [InlineData("""{"method":"POST","path":"/Users","PATH":"/Users","bulkId":"bad","data":{0}}""")]
    [InlineData("""{"method":"POST","path":"/Users","bulkId":"bad","unknown":1,"unknown":2,"data":{0}}""")]
    [InlineData("""{"method":"POST","path":"/Users","bulkId":"bad","data":{1}"userName":"other"}}""")]
    [InlineData("""{"method":"POST","path":"/Users","bulkId":"bad","data":{1}"{2}":"other"}}""")]
    [InlineData("""{"method":"POST","path":"/Users","bulkId":"bad","data":{1}"USERNAME":"other"}}""")]
    [InlineData(
        """{"method":"POST","path":"/Users","bulkId":"bad","data":{1}"name":{"givenName":"a","givenName":"b"}}}""")]
    public async Task PostBulk_OperationRepeatsAMemberName_ReportsItsErrorAndRunsTheIndependentCreate(
        string operation
    )
    {
        // Arrange
        const string data = """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"rejected",""";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var invalid = operation
            .Replace("{0}", data[..^1] + "}", StringComparison.Ordinal)
            .Replace("{1}", data, StringComparison.Ordinal)
            .Replace("{2}", @"\u0075serName", StringComparison.Ordinal);

        // Act
        using var result = await host.PostAsync(invalid + "," + RepeatedSurvivor, cancellationToken);
        var parts = result.Operations;
        var stored = await host.ReadAsync(
            (db, callbackCancellationToken) => db
                .Set<ScimUser>()
                .Select(user => user.UserName)
                .ToArrayAsync(callbackCancellationToken),
            cancellationToken);

        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(2, parts.GetArrayLength());
        Assert.Equal("400", Text(parts[0], "status"));
        Assert.False(
            parts[0]
                .TryGetProperty("location", out _));

        AssertRepeatedMembers(
            parts[0]
                .GetProperty("response"));

        Assert.Equal("201", Text(parts[1], "status"));
        Assert.Equal("survivor", Assert.Single(stored));
        Assert.Equal(1, journal);
    }

    [Fact]
    public async Task PostBulk_OperationRepeatsAMemberNameAtTheErrorThreshold_SkipsTheNextOperation()
    {
        // Arrange
        const string invalid = """
            {"method":"POST","path":"/Users","bulkId":"bad",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"rejected","userName":"other"}}
            """;

        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);

        // Act
        using var result = await host.PostAsync(invalid + "," + RepeatedSurvivor, 1, cancellationToken);
        var parts = result.Operations;
        var anyUsers = await host.AnyAsync<ScimUser>(cancellationToken);
        var anyJournal = await host.AnyAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(2, parts.GetArrayLength());
        Assert.Equal("400", Text(parts[0], "status"));
        AssertRepeatedMembers(
            parts[0]
                .GetProperty("response"));

        Assert.Equal("424", Text(parts[1], "status"));
        Assert.Equal(
            "The Bulk error threshold was reached before this operation.",
            Text(
                parts[1]
                    .GetProperty("response"),
                "detail"));

        Assert.False(anyUsers);
        Assert.False(anyJournal);
    }

    private static void AssertRepeatedMembers(
        JsonElement error
    )
    {
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    error
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal("400", Text(error, "status"));
        Assert.False(error.TryGetProperty("scimType", out _));
        Assert.Equal(RepeatedMembers, Text(error, "detail"));
    }
}
