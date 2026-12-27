using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string RetentionCheckUser =
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"retention-check"}""";

    private const string RetentionCheckBulk =
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":["""
        + """{"method":"POST","bulkId":"one","path":"/Users","data":"""
        + RetentionCheckUser
        + "}]}";

    private static readonly DateTimeOffset s_resultClockStart = new(
        2026,
        1,
        2,
        3,
        4,
        5,
        TimeSpan.Zero);

    [Theory]
    [InlineData("get")]
    [InlineData("wait")]
    [InlineData("bulk")]
    public async Task ReadResult_RetentionBoundaryReachedDuringTheFinalGrant_Returns404WithoutTheResult(
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await ArrangeRetentionBoundaryAsync(mode, cancellationToken);

        // Act
        using var response = path is not null
            ? await SendAsync(HttpMethod.Get, path, cancellationToken)
            : await SendAsync(
                HttpMethod.Post,
                mode == "bulk"
                    ? "Bulk"
                    : "Users",
                new AsyncSend(
                    mode == "bulk"
                        ? RetentionCheckBulk
                        : RetentionCheckUser)
                {
                    Async = true,
                    Wait = 10,
                },
                cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        Assert.Null(response.Headers.Location);
        Assert.DoesNotContain(
            "retention-check",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("completed")]
    [InlineData("conditional")]
    [InlineData("removed")]
    public async Task ReadResult_GrantWithdrawnBeforeTheRelease_Returns404WithoutStatusOrValidator(
        string state
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (path, tag) = await ArrangeSingleResultAsync(state, cancellationToken);
        var reads = 0;
        _authority.CanReadHistoricalSubject = _ => ++reads == 1;

        // Act
        using var result = await SendAsync(
            state == "conditional"
                ? HttpMethod.Head
                : HttpMethod.Get,
            path,
            new AsyncSend
            {
                NoneMatch = state == "conditional"
                    ? tag
                    : null,
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
        Assert.Null(result.Headers.ETag);
        Assert.False(result.Headers.Contains("Set-Txn"));
        Assert.Null(result.Headers.Location);
        Assert.NotEqual("application/secevent+jwt", result.Content.Headers.ContentType?.MediaType);
    }

    /// <summary>
    /// Restarts on a clock that jumps past the retention period on the second historical grant check; in "get" mode the
    /// result is completed first and its path returned.
    /// </summary>
    private async Task<string?> ArrangeRetentionBoundaryAsync(
        string mode,
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        var clock = new ResultClock();
        await StartAsync(new AsyncHostOptions { Clock = clock }, cancellationToken);
        _authority.CanRun = true;
        string? path = null;
        if (mode == "get")
        {
            using var accepted = await SendAsync(
                HttpMethod.Post,
                "Users",
                new AsyncSend(RetentionCheckUser) { Async = true },
                cancellationToken);

            path = "AsyncResults/"
                + accepted
                    .Headers
                    .GetValues("Set-Txn")
                    .Single();

            await ResultAsync(path, cancellationToken);
        }

        var checks = 0;
        _authority.CanReadHistoricalSubject = _ =>
        {
            if (++checks == 2)
            {
                clock.Expire();
            }

            return true;
        };

        return path;
    }

    private async Task<(string Path, string? Tag)> ArrangeSingleResultAsync(
        string state,
        CancellationToken cancellationToken
    )
    {
        _authority.CanRun = state != "pending";
        using var submitted = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(
                """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"deferred-employee"}
                """) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, submitted.StatusCode);
        var txn = submitted
            .Headers
            .GetValues("Set-Txn")
            .Single();

        var path = "AsyncResults/" + txn;
        string? tag = null;
        if (state != "pending")
        {
            await ResultAsync(path, cancellationToken);
            using var head = await SendAsync(HttpMethod.Head, path, cancellationToken);
            tag = Assert
                .IsType<EntityTagHeaderValue>(head.Headers.ETag)
                .ToString();
        }

        if (state == "removed")
        {
            await using var di = App.Services.CreateAsyncScope();
            var store = di.ServiceProvider.GetRequiredService<IScimAsyncStore>();
            var evidence = await store.EvidenceAsync(txn, s_originalScope, DateTimeOffset.MinValue, cancellationToken)
                ?? throw new InvalidOperationException("The arranged transaction has no evidence.");

            RequireOutcome(1, await store.PurgeAsync(evidence.Completed, 1, cancellationToken));
        }

        return (path, tag);
    }

    private sealed class ResultClock : TimeProvider
    {
        private long _days;
        private long _readings;

        // WHY: The worker looks again one tick after an attempt without a result. On a clock that stands still, that
        // attempt would never be due.
        public override DateTimeOffset GetUtcNow() => s_resultClockStart
            .AddDays(Interlocked.Read(ref _days))
            .AddTicks(Interlocked.Increment(ref _readings));

        internal void Expire() => Interlocked.Exchange(ref _days, 7);
    }
}
