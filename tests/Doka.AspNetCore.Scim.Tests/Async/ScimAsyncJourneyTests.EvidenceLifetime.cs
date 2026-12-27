using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

/// <summary>How long the worker keeps the evidence of an operation after its result is gone.</summary>
public sealed partial class ScimAsyncJourneyTests
{
    [Fact]
    public void HistoryLifetime_DefaultOptions_IsNinetyDays()
    {
        // Act
        var options = new ScimAsyncOptions();

        // Assert
        Assert.Equal(TimeSpan.FromDays(90), options.HistoryLifetime);
    }

    // WHY: The worker removes evidence in the same pass that ends a later operation, so the later result proves that
    // the pass ran at the time of the clock.
    [Theory]
    [InlineData(null, 89)]
    [InlineData(30, 29)]
    public async Task Evidence_WorkerPassBeforeTheHistoryLifetime_KeepsIt(
        int? configuredDays,
        int days
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new AsyncClock();
        var transaction = await ArrangeEvidenceAsync(configuredDays, clock, cancellationToken);
        clock.Advance(TimeSpan.FromDays(days));

        // Act
        await RunCompletePassAsync(cancellationToken);

        // Assert
        Assert.True(await HasEvidenceAsync(transaction, cancellationToken));
    }

    [Theory]
    [InlineData(null, 90)]
    [InlineData(30, 30)]
    public async Task Evidence_WorkerPassAfterTheHistoryLifetime_RemovesIt(
        int? configuredDays,
        int days
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new AsyncClock();
        var transaction = await ArrangeEvidenceAsync(configuredDays, clock, cancellationToken);
        clock.Advance(TimeSpan.FromDays(days) + TimeSpan.FromMinutes(1));

        // Act
        await RunCompletePassAsync(cancellationToken);

        // Assert
        Assert.False(await HasEvidenceAsync(transaction, cancellationToken));
    }

    // WHY: The lifetime counts from the completion. Neither a read nor a restart may renew it.
    [Fact]
    public async Task Evidence_ReadAndRestartedBeforeTheHistoryLifetime_StillEndsAtTheLifetime()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new AsyncClock();
        var transaction = await ArrangeEvidenceAsync(30, clock, cancellationToken);
        clock.Advance(TimeSpan.FromDays(20));
        RequireOutcome(
            1,
            await HasEvidenceAsync(transaction, cancellationToken)
                ? 1
                : 0);

        await RestartWithOptionsAsync(EvidenceOptions(30), clock, cancellationToken);
        clock.Advance(TimeSpan.FromDays(10) + TimeSpan.FromMinutes(1));

        // Act
        await RunCompletePassAsync(cancellationToken);

        // Assert
        Assert.False(await HasEvidenceAsync(transaction, cancellationToken));
    }

    [Fact]
    public async Task GetBulkChild_EvidenceOfAnEarlierPartRemoved_KeepsTheLaterPart()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (directory, clock) = await ArrangeStaggeredBulkAsync(cancellationToken);
        var batch = directory["AsyncResults/".Length..];
        await using var scope = App.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimAsyncStore>();
        var firstEnd = clock.GetUtcNow() - TimeSpan.FromDays(2);
        await store.PurgeAsync(firstEnd, 32, cancellationToken);

        // Act
        await store.PurgeEvidenceAsync(firstEnd, 32, cancellationToken);

        // Assert
        Assert.False(await HasEvidenceAsync(ScimSecurityEvents.BulkTransaction(batch, 0), cancellationToken));
        Assert.True(await HasEvidenceAsync(ScimSecurityEvents.BulkTransaction(batch, 2), cancellationToken));
        Assert.NotEmpty(await ResultAsync(directory + "/2", cancellationToken));
    }

    private static ScimAsyncOptions EvidenceOptions(
        int? days
    ) => days is { } configured
        ? new ScimAsyncOptions
        {
            WorkerInterval = TimeSpan.FromMilliseconds(50),
            RetryDelay = s_promptRetry,
            MaximumRetryDelay = s_promptRetry,
            HistoryLifetime = TimeSpan.FromDays(configured),
        }
        : new ScimAsyncOptions
        {
            WorkerInterval = TimeSpan.FromMilliseconds(50),
            RetryDelay = s_promptRetry,
            MaximumRetryDelay = s_promptRetry,
        };

    private async Task<string> ArrangeEvidenceAsync(
        int? configuredDays,
        AsyncClock clock,
        CancellationToken cancellationToken
    )
    {
        await RestartWithOptionsAsync(EvidenceOptions(configuredDays), clock, cancellationToken);
        _authority.CanRun = true;
        var transaction = await AcceptAsync("Users", WaitingUser, cancellationToken);
        await ResultAsync("AsyncResults/" + transaction, cancellationToken);

        return transaction;
    }

    /// <summary>Lets the worker finish a pass that began after this call.</summary>
    private async Task RunCompletePassAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: The first operation can end in a pass that already ran. The second one ends in a later pass, so the
        // first of the two passes finished its removals before.
        foreach (var name in (string[])["first-probe", "second-probe", "third-probe"])
        {
            var transaction = await AcceptAsync(
                "Users",
                $$"""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{name}}"}""",
                cancellationToken);

            await ResultAsync("AsyncResults/" + transaction, cancellationToken);
        }
    }

    private async Task<bool> HasEvidenceAsync(
        string transaction,
        CancellationToken cancellationToken
    )
    {
        await using var scope = App.Services.CreateAsyncScope();

        return await scope
            .ServiceProvider
            .GetRequiredService<IScimAsyncStore>()
            .EvidenceAsync(transaction, s_originalScope, DateTimeOffset.MinValue, cancellationToken) is not null;
    }
}
