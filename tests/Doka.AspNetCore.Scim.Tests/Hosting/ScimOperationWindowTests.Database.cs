using Microsoft.Data.Sqlite;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed partial class ScimOperationWindowTests
{
    // WHY: SqlClient ends a command whose token was cancelled with a database error; the injected failure follows
    // the exhaustion of the budget in the same way.
    [Theory]
    [MemberData(nameof(Entries))]
    public async Task Send_DatabaseReportsTheExhaustedCommandAsAnError_Returns503WithoutEffect(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken);
        var before = await fixture.StateAsync(cancellationToken);
        var clock = fixture.Clock;
        fixture.Failure.Arm(
            (_, _) =>
            {
                clock.Jump(s_beyond);
                return true;
            },
            requestsOnly: true);

        // Act
        var (status, body) = await fixture.SendAsync(entry, cancellationToken);

        // Assert
        Assert.True(fixture.Failure.Fired);
        AssertExhausted(status, body);
        Assert.Equal(before, await fixture.StateAsync(cancellationToken));
    }

    [Theory]
    [InlineData("POST /Users")]
    [InlineData("PUT /Users/{id}")]
    [InlineData("PATCH /Users/{id}")]
    [InlineData("DELETE /Users/{id}")]
    [InlineData("POST /Bulk")]
    public async Task Send_CommitFailsAfterTheBudget_ReportsAnUnconfirmedChange(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken);
        var before = await fixture.StateAsync(cancellationToken);
        var clock = fixture.Clock;
        fixture.Commit.BeforeFailure = () => clock.Jump(s_beyond);

        // Act
        var (status, body) = await fixture.SendAsync(entry, cancellationToken);

        // Assert
        Assert.Null(fixture.Commit.BeforeFailure);
        Assert.Equal(500, status);
        Assert.DoesNotContain(Exhausted, body, StringComparison.Ordinal);
        Assert.NotEqual(before, await fixture.StateAsync(cancellationToken));
    }

    /// <summary>Reports a database error for the next request transaction although the database stored it.</summary>
    private sealed class CommitFailure : DbTransactionInterceptor
    {
        internal Action? BeforeFailure { get; set; }

        public override Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (BeforeFailure is not { } prepare)
            {
                return Task.CompletedTask;
            }

            BeforeFailure = null;
            prepare();

            throw new SqliteException("Injected commit failure.", 10);
        }
    }
}
