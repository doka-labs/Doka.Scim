namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string UserThenGroupRequest = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","bulkId":"first","path":"/Users",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"test","title":"fixture-initial"}},
        {"method":"POST","bulkId":"second","path":"/Groups",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"team",
        "members":[{"value":"bulkId:first"}]}}]}
        """;

    [Fact]
    public async Task PostBulk_GrantRevokedAfterTheCircularCommit_Returns503WithoutTheEnvelope()
    {
        // Arrange
        const string payload = """
            {"method":"POST","bulkId":"one","path":"/Groups",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],
            "displayName":"team","members":[{"value":"bulkId:one","type":"Group"}]}}
            """;

        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var isolation = host.Isolation;
        isolation.AllowGroup = true;
        var afterCommit = new AfterBulkCommit(commit =>
        {
            if (commit == 1)
            {
                isolation.HiddenField = "members.value";
            }
        });

        host.AfterCommit = afterCommit;
        using var content = new StringContent(
            "{\"schemas\":" + JsonSerializer.Serialize(s_bulkSchemas) + ",\"Operations\":[" + payload + "]}",
            Encoding.UTF8,
            "application/scim+json");

        // Act
        using var response = await host.Client.PostAsync("Bulk", content, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var commits = afterCommit.Commits;
        var attempts = isolation.Attempts;
        var writes = await DistinctJournalOperationsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("Operations", body, StringComparison.Ordinal);
        Assert.Equal(1, commits);
        Assert.Equal(0, attempts);
        Assert.Equal(1, writes);
    }

    [Fact]
    public async Task PostBulk_GrantRevokedAfterTheParallelCommits_Returns503WithoutTheEnvelope()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var isolation = host.Isolation;
        using var created = await host.ArrangeAsync(
            """
            {"method":"POST","bulkId":"one","path":"/Users",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"first"}},
            {"method":"POST","bulkId":"two","path":"/Users",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"second"}}
            """,
            cancellationToken);

        var payload = string.Join(
            ',',
            created
                .RootElement
                .GetProperty("Operations")
                .EnumerateArray()
                .Select(part => JsonSerializer.Serialize(
                    new
                    {
                        method = "PATCH",
                        path = "/Users/" + ResourceId(part),
                        data = new
                        {
                            schemas = s_patchSchemas,
                            Operations = new[]
                            {
                                new
                                {
                                    op = "replace",
                                    path = "displayName",
                                    value = "fixture-initial",
                                },
                            },
                        },
                    })));

        var afterCommit = new AfterBulkCommit(commit =>
        {
            if (commit == 2)
            {
                isolation.HiddenField = "userName";
            }
        });

        host.AfterCommit = afterCommit;
        using var content = new StringContent(
            "{\"schemas\":" + JsonSerializer.Serialize(s_bulkSchemas) + ",\"Operations\":[" + payload + "]}",
            Encoding.UTF8,
            "application/scim+json");

        // Act
        using var response = await host.Client.PostAsync("Bulk", content, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var commits = afterCommit.Commits;
        var attempts = isolation.Attempts;
        var writes = await DistinctJournalOperationsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("Operations", body, StringComparison.Ordinal);
        Assert.Equal(2, commits);
        Assert.Equal(2, attempts);
        Assert.Equal(4, writes);
    }

    [Theory]
    [InlineData("unchanged")]
    [InlineData("equivalent-types")]
    public async Task PostBulk_GrantStillCurrentAfterTheDependentOperation_ReturnsTheEarlierResult(
        string change
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        ChangeGrantOnGroupAuthorization(host.Isolation, change);

        // Act
        using var reply = await host.PostEnvelopeAsync("Bulk", UserThenGroupRequest, cancellationToken);
        var first = reply.Operations[0];
        var users = await StoredAsync<ScimUser>(host, cancellationToken);
        var groups = await StoredAsync<ScimGroup>(host, cancellationToken);
        var writes = await DistinctJournalOperationsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Equal("201", Text(first, "status"));
        Assert.Equal("fixture-initial", Text(first.GetProperty("response"), "title"));
        Assert.Single(users);
        Assert.Single(groups);
        Assert.Equal(2, writes);
    }

    [Theory]
    [InlineData("field", HttpStatusCode.ServiceUnavailable)]
    [InlineData("endpoint", HttpStatusCode.NotImplemented)]
    [InlineData("changed-type", HttpStatusCode.ServiceUnavailable)]
    public async Task PostBulk_GrantChangedAfterTheDependentOperation_WithholdsTheCommittedResults(
        string change,
        HttpStatusCode expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        ChangeGrantOnGroupAuthorization(host.Isolation, change);
        using var content = new StringContent(UserThenGroupRequest, Encoding.UTF8, "application/scim+json");

        // Act
        using var response = await host.Client.PostAsync("Bulk", content, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var users = await StoredAsync<ScimUser>(host, cancellationToken);
        var groups = await StoredAsync<ScimGroup>(host, cancellationToken);
        var writes = await DistinctJournalOperationsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(expected, response.StatusCode);
        Assert.DoesNotContain("fixture-initial", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Operations", body, StringComparison.Ordinal);
        Assert.Null(response.Headers.ETag);
        Assert.Null(response.Headers.Location);
        Assert.Single(users);
        Assert.Single(groups);
        Assert.Equal(2, writes);
    }

    private static void ChangeGrantOnGroupAuthorization(
        Isolation isolation,
        string change
    )
    {
        isolation.AllowGroup = true;
        isolation.OnGroupAuthorization = () =>
        {
            if (change == "field")
            {
                isolation.HiddenField = "title";
            }

            if (change == "endpoint")
            {
                isolation.BulkDisabled = true;
            }

            if (change is "equivalent-types" or "changed-type")
            {
                isolation.ResourceTypes = isolation
                    .ResourceTypes
                    .Select(type => new ScimResourceTypeDefinition(
                        type.Name,
                        type.Endpoint,
                        change == "changed-type" && type.Name == "User"
                            ? new ScimSchemaDefinition(type.BaseSchema.Id, "Alternate", [])
                            : type.BaseSchema,
                        type.Extensions)
                    {
                        Id = type.Id,
                        Description = type.Description,
                    })

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray();
            }
        };
    }

    private static Task<List<TEntity>> StoredAsync<TEntity>(
        BulkHost host,
        CancellationToken cancellationToken
    )
        where TEntity : class => host.ReadAsync(
        (db, callbackCancellationToken) => db
            .Set<TEntity>()
            .AsNoTracking()
            .ToListAsync(callbackCancellationToken),
        cancellationToken);

    private static Task<int> DistinctJournalOperationsAsync(
        BulkHost host,
        CancellationToken cancellationToken
    ) => host.ReadAsync(
        (db, callbackCancellationToken) => db
            .Set<ScimJournalEntry>()
            .Select(row => row.OperationId)
            .Distinct()
            .CountAsync(callbackCancellationToken),
        cancellationToken);
}
