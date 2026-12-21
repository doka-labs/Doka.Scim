using System.Globalization;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string MissingManagerBulk = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","path":"/Users","bulkId":"child",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],"userName":"child",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"manager":{"value":"bulkId:parent"}}}},
        {"method":"POST","path":"/Users","bulkId":"parent",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],"userName":"parent",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"manager":{"value":"bulkId:absent"}}}},
        {"method":"POST","path":"/Users","bulkId":"peer",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"independent"}}]}
        """;

    [Theory]
    [InlineData("1", 0, "404")]
    [InlineData("1", 1, "424")]
    [InlineData("99999999999999999999999999999999999999", 0, "404")]
    [InlineData("99999999999999999999999999999999999999", 1, "201")]
    public async Task GetBulkChild_DeferredFailOnErrorsThreshold_AppliesTheThresholdToTheFollowingCreate(
        string threshold,
        int index,
        string status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var pending = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(
                $$$"""
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"failOnErrors":{{{threshold}}},
                "Operations":[
                {"method":"DELETE","path":"/Users/missing"},
                {"method":"POST","bulkId":"new","path":"/Users",
                "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"after-error"}}]}
                """) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, pending.StatusCode);
        var directory = "AsyncResults/"
            + pending
                .Headers
                .GetValues("Set-Txn")
                .Single();

        _authority.CanRun = true;

        // Act
        var token = await ResultAsync(
            directory + "/" + index.ToString(CultureInfo.InvariantCulture),
            cancellationToken);

        // Assert
        var claims = await ScimSetCodec.VerifyAsync(token, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            status,
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [InlineData(false, HttpStatusCode.OK)]
    [InlineData(true, HttpStatusCode.Accepted)]
    public async Task PostBulk_MissingManagerReference_FailsTheDependentCreatesAndKeepsTheIndependentOne(
        bool deferred,
        HttpStatusCode status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.CanRun = true;

        // Act
        var outcome = await PostAndCompleteBulkAsync(MissingManagerBulk, deferred, cancellationToken);

        // Assert
        Assert.Equal(status, outcome.Status);

        Assert.Equal(
            ["child", "parent", "peer"],
            outcome.Parts.Select(part => part
                .GetProperty("bulkId")
                .GetString()));

        Assert.Equal(
            ["400", "400", "201"],
            outcome.Parts.Select(part => part
                .GetProperty("status")
                .GetString()));

        Assert.All(
            outcome.Parts.Take(2),
            part => Assert.Equal(
                "invalidValue",
                part
                    .GetProperty("response")
                    .GetProperty("scimType")
                    .GetString()));
    }

    [Fact]
    public async Task GetBulkChild_DeferredMissingManagerReference_BindsEachCompletionToItsOriginalIndex()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.CanRun = true;

        // Act
        var outcome = await PostAndCompleteBulkAsync(MissingManagerBulk, true, cancellationToken);

        // Assert
        Assert.NotNull(outcome.Txn);
        Assert.Equal(
            Enumerable
                .Range(0, 3)
                .Select(index => ScimSecurityEvents.BulkTransaction(outcome.Txn, index)),
            outcome.Transactions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostBulk_MissingManagerReference_CommitsAndJournalsOnlyTheIndependentUser(
        bool deferred
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.CanRun = true;

        // Act
        await PostAndCompleteBulkAsync(MissingManagerBulk, deferred, cancellationToken);

        // Assert
        await using var lifetime = App.Services.CreateAsyncScope();
        var db = lifetime.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            "independent",
            await db
                .Set<ScimUser>()
                .Select(user => user.UserName)
                .SingleAsync(cancellationToken));

        Assert.Equal(
            1,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    /// <summary>
    /// Sends the bulk request and, when it is deferred, waits for and verifies every part completion.
    /// </summary>
    private async Task<BulkOutcome> PostAndCompleteBulkAsync(
        string payload,
        bool deferred,
        CancellationToken cancellationToken
    )
    {
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(payload) { Async = deferred },
            cancellationToken);

        List<JsonElement> parts = [];
        List<string?> transactions = [];
        if (!deferred)
        {
            using var body = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
            foreach (var part in body
                .RootElement
                .GetProperty("Operations")
                .EnumerateArray())
            {
                parts.Add(part.Clone());
                transactions.Add(null);
            }

            return new BulkOutcome(response.StatusCode, null, transactions, parts);
        }

        var txn = response
            .Headers
            .GetValues("Set-Txn")
            .Single();

        for (var index = 0; index < 3; index++)
        {
            var token = await ResultAsync(
                FormattableString.Invariant($"AsyncResults/{txn}/{index}"),
                cancellationToken);

            var claims = await ScimSetCodec.VerifyAsync(token, Authority.Issuer, Authority.Audience, _authority.Key);
            transactions.Add(
                claims
                    .GetProperty("txn")
                    .GetString());

            parts.Add(
                claims
                    .GetProperty("events")
                    .GetProperty(ScimEventUris.AsyncResponse)
                    .Clone());
        }

        return new BulkOutcome(response.StatusCode, txn, transactions, parts);
    }

    private sealed record BulkOutcome(
        HttpStatusCode Status,
        string? Txn,
        List<string?> Transactions,
        List<JsonElement> Parts
    );
}
