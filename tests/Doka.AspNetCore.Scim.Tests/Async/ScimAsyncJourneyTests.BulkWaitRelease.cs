namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string PrivateUsersBulk = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","bulkId":"one","path":"/Users",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"first-private"}},
        {"method":"POST","bulkId":"two","path":"/Users",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"second-private"}}]}
        """;

    [Theory]
    [InlineData("denied")]
    [InlineData("revision")]
    [InlineData("unchanged")]
    public async Task PostBulk_WaitedTwoPartResult_ChecksTheFirstPartAgainAfterPreparingTheSecond(
        string policy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var recheck = ArrangeFirstPartRecheck(policy);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(PrivateUsersBulk)
            {
                Async = true,
                Wait = 10,
            },
            cancellationToken);

        // Assert
        Assert.True(recheck.SawSecond);
    }

    [Theory]
    [InlineData("denied")]
    [InlineData("revision")]
    public async Task PostBulk_FirstPartGrantChangedWhileTheSecondWasPrepared_Returns404WithoutAnyPart(
        string policy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        ArrangeFirstPartRecheck(policy);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(PrivateUsersBulk)
            {
                Async = true,
                Wait = 10,
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.DoesNotContain("private", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Operations", body, StringComparison.Ordinal);
        Assert.False(response.Headers.Contains("Set-Txn"));
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task PostBulk_GrantsUnchangedThroughTheWait_Returns200WithBothPartsInOrder()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        ArrangeFirstPartRecheck("unchanged");

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(PrivateUsersBulk)
            {
                Async = true,
                Wait = 10,
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            ["first-private", "second-private"],
            BulkParts(await ReadAsync(response, cancellationToken))
                .Select(part => part
                    .GetProperty("response")
                    .GetProperty("userName")
                    .GetString()));
    }

    [Theory]
    [InlineData("denied")]
    [InlineData("revision")]
    [InlineData("unchanged")]
    public async Task PostBulk_WaitedTwoPartResult_CommitsAndJournalsBothUsers(
        string policy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        ArrangeFirstPartRecheck(policy);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(PrivateUsersBulk)
            {
                Async = true,
                Wait = 10,
            },
            cancellationToken);

        // Assert
        await using var di = App.Services.CreateAsyncScope();
        var db = di.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            2,
            await db
                .Set<ScimUser>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            2,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    /// <summary>
    /// Watches the historical grant checks; once the second part was checked, the next check of the first part either
    /// passes, changes the disclosure revision, or is denied.
    /// </summary>
    private FirstPartRecheck ArrangeFirstPartRecheck(
        string policy
    )
    {
        _authority.CanRun = true;
        var recheck = new FirstPartRecheck();
        _authority.CanReadHistoricalSubject = id =>
        {
            recheck.First ??= id;
            if (id != recheck.First)
            {
                recheck.SawSecond = true;
            }

            if (recheck.SawSecond
                && id == recheck.First)
            {
                if (policy == "revision")
                {
                    _authority.DisclosureRevision = "changed";
                }

                if (policy == "denied")
                {
                    return false;
                }
            }

            return true;
        };

        return recheck;
    }

    private sealed class FirstPartRecheck
    {
        internal string? First { get; set; }

        internal bool SawSecond { get; set; }
    }
}
