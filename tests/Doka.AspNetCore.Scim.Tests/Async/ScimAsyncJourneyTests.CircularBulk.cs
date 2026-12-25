using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string ResumedCycle = "resumed";
    private const string ConflictingCycle = "conflicting";
    private const string RevokedCycle = "revoked";
    private const string EnterpriseUser = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User";

    private const string CircularBulk = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","path":"/Users","bulkId":"a","data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],"userName":"first",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"manager":{"value":"bulkId:b"}}}},
        {"method":"POST","path":"/Users","bulkId":"b","data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],"userName":"second",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"manager":{"value":"bulkId:a"}}}},
        {"method":"POST","path":"/Users","bulkId":"c","data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],
        "userName":"separate"}}]}
        """;

    [Theory]
    [InlineData(ResumedCycle, "201", "201", "201")]
    [InlineData(ConflictingCycle, "409", "409", "201")]
    [InlineData(RevokedCycle, "403", "409", "201")]
    public async Task GetBulkChild_DeferredCircularCreates_CommitTogetherOrFailTogether(
        string scenario,
        string first,
        string second,
        string separate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await AcceptCycleAsync(scenario, cancellationToken);

        // Act
        var claims = await ReadCycleCompletionsAsync(txn, cancellationToken);

        // Assert
        Assert.Equal(
            [first, second, separate],
            claims.Select(claim => claim
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString()));
    }

    [Theory]
    [InlineData(ResumedCycle)]
    [InlineData(ConflictingCycle)]
    [InlineData(RevokedCycle)]
    public async Task GetBulkChild_DeferredCircularCreates_BindEachCompletionToItsOriginalIndex(
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await AcceptCycleAsync(scenario, cancellationToken);

        // Act
        var claims = await ReadCycleCompletionsAsync(txn, cancellationToken);

        // Assert
        Assert.Equal(
            Enumerable
                .Range(0, 3)
                .Select(index => ScimSecurityEvents.BulkTransaction(txn, index)),
            claims.Select(claim => claim
                .GetProperty("txn")
                .GetString()));
    }

    [Fact]
    public async Task GetBulkChild_CircularCreatesResumedAfterARestart_ReferenceEachOtherAsManagers()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await AcceptCycleAsync(ResumedCycle, cancellationToken);

        // Act
        var claims = await ReadCycleCompletionsAsync(txn, cancellationToken);

        // Assert
        var ids = claims
            .Select(CompletionSubjectId)
            .ToArray();

        var managers = claims
            .Take(2)
            .Select(claim => claim
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("response")
                .GetProperty(EnterpriseUser)
                .GetProperty("manager")
                .GetProperty("value")
                .GetString())
            .ToArray();

        Assert.Equal([ids[1], ids[0]], managers);
    }

    [Fact]
    public async Task GetBulkChild_ConflictingCircularCreates_AttributeTheUniquenessErrorOnlyToTheConflictingPart()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await AcceptCycleAsync(ConflictingCycle, cancellationToken);

        // Act
        var claims = await ReadCycleCompletionsAsync(txn, cancellationToken);

        // Assert
        var errorTypes = claims
            .Take(2)
            .Select(claim => claim
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("response")
                .TryGetProperty("scimType", out var errorType)
                ? errorType.GetString()
                : null)
            .ToArray();

        Assert.Equal([null, "uniqueness"], errorTypes);
    }

    [Theory]
    [InlineData(ResumedCycle, 0)]
    [InlineData(ResumedCycle, 1)]
    [InlineData(ResumedCycle, 2)]
    [InlineData(ConflictingCycle, 2)]
    [InlineData(RevokedCycle, 2)]
    public async Task GetUser_CompletionSubjectOfACommittedCircularPart_ReturnsTheUser(
        string scenario,
        int index
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await AcceptCycleAsync(scenario, cancellationToken);
        var claims = await ReadCycleCompletionsAsync(txn, cancellationToken);

        // Act
        using var read = await SendAsync(
            HttpMethod.Get,
            "Users/" + CompletionSubjectId(claims[index]),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    [Theory]
    [InlineData(ConflictingCycle, 0)]
    [InlineData(ConflictingCycle, 1)]
    [InlineData(RevokedCycle, 0)]
    [InlineData(RevokedCycle, 1)]
    public async Task GetUser_CompletionSubjectOfARolledBackCircularPart_Returns404(
        string scenario,
        int index
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await AcceptCycleAsync(scenario, cancellationToken);
        var claims = await ReadCycleCompletionsAsync(txn, cancellationToken);

        // Act
        using var read = await SendAsync(
            HttpMethod.Get,
            "Users/" + CompletionSubjectId(claims[index]),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
    }

    [Theory]
    [InlineData(ResumedCycle, 3)]
    [InlineData(ConflictingCycle, 1)]
    [InlineData(RevokedCycle, 1)]
    public async Task PostBulk_DeferredCircularCreates_StoreAndJournalOnlyTheCommittedUsers(
        string scenario,
        int committed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await AcceptCycleAsync(scenario, cancellationToken);

        // Act
        await ReadCycleCompletionsAsync(txn, cancellationToken);

        // Assert
        await using var di = App.Services.CreateAsyncScope();
        var db = di.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            committed,
            await db
                .Set<ScimUser>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            committed,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    [Fact]
    public async Task PostBulk_WaitedUntilTheDurableCompletion_ReturnsOneNormalBulkResponseInOriginalOrder()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.CanRun = true;

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(
                """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
                {"method":"POST","bulkId":"during-wait","path":"/Users",
                "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"during-wait"}}]}
                """)
            {
                Async = true,
                Wait = 5,
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Txn"));
        using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        var entry = Assert.Single(
            document
                .RootElement
                .GetProperty("Operations")
                .EnumerateArray());

        Assert.Equal(
            "201",
            entry
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "during-wait",
            entry
                .GetProperty("bulkId")
                .GetString());

        Assert.Equal(
            "during-wait",
            entry
                .GetProperty("response")
                .GetProperty("userName")
                .GetString());
    }

    private static string CompletionSubjectId(
        JsonElement claims
    )
    {
        var subject = Assert.IsType<string>(
            claims
                .GetProperty("sub_id")
                .GetProperty("uri")
                .GetString(),
            exactMatch: false);

        return subject[(subject.LastIndexOf('/') + 1)..];
    }

    /// <summary>
    /// Accepts the circular bulk while the worker is held, then prepares the scenario: a host restart for the resumed
    /// cycle, a duplicate user name inside the cycle for the conflicting one, and a revoked display grant for the
    /// revoked one.
    /// </summary>
    private async Task<string> AcceptCycleAsync(
        string scenario,
        CancellationToken cancellationToken
    )
    {
        _authority.CanRun = false;
        var request = scenario switch
        {
            ConflictingCycle => CircularBulk
                .Replace("\"first\"", "\"rolled-back\"", StringComparison.Ordinal)
                .Replace("\"second\"", "\"rolled-back\"", StringComparison.Ordinal)
                .Replace("\"separate\"", "\"independent\"", StringComparison.Ordinal),
            RevokedCycle => CircularBulk
                .Replace("\"first\"", "\"revoked\",\"displayName\":\"restricted\"", StringComparison.Ordinal)
                .Replace("\"second\"", "\"peer\"", StringComparison.Ordinal)
                .Replace("\"separate\"", "\"permitted\"", StringComparison.Ordinal),
            _ => CircularBulk,
        };

        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(request) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, accepted.StatusCode);
        var txn = accepted
            .Headers
            .GetValues("Set-Txn")
            .Single();

        if (scenario == ResumedCycle)
        {
            Client.Dispose();
            await App.StopAsync(cancellationToken);
            await App.DisposeAsync();
            await StartAsync(cancellationToken);
        }

        _authority.RevokeCycleDisplay = scenario == RevokedCycle;

        return txn;
    }

    private async Task<JsonElement[]> ReadCycleCompletionsAsync(
        string txn,
        CancellationToken cancellationToken
    )
    {
        _authority.CanRun = true;
        var claims = new JsonElement[3];
        for (var index = 0; index < claims.Length; index++)
        {
            var token = await ResultAsync(
                "AsyncResults/" + txn + "/" + index.ToString(CultureInfo.InvariantCulture),
                cancellationToken);

            claims[index] = ScimSetCodec.Verify(token, Authority.Issuer, Authority.Audience, _authority.Key);
        }

        return claims;
    }
}
