namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimJournalSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task SetRetentionAsync_HostWithoutQueryTracking_StoresThePolicy(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await RetentionRun.StartAsync(Server, databaseLevel, efLevel);
        DisableTracking(run.Context);

        // Act
        await run.Journal.SetRetentionAsync(ScimJournalValues.AuditScope, TimeSpan.FromDays(30), TestCancellationToken);

        // Assert
        var stored = await run.Journal.GetRetentionAsync(ScimJournalValues.AuditScope, TestCancellationToken);
        Assert.Equal(TimeSpan.FromDays(30), stored.Retention);
    }

    [Theory]
    [DatabaseLines]
    public async Task PurgeDueAsync_HostWithoutQueryTracking_RemovesAndCountsTheExpiredEntry(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await RetentionRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(RetentionStage.OtherExtended);
        DisableTracking(run.Context);

        // Act
        var removed = await run.Journal.PurgeDueAsync(10, TestCancellationToken);

        // Assert
        var stored = await run.Journal.GetRetentionAsync(ScimJournalValues.AuditScope, TestCancellationToken);
        Assert.Equal((1, 1L), (removed, stored.ExpiredRemoved));
    }

    [Theory]
    [DatabaseLines]
    public async Task EraseAsync_HostWithoutQueryTracking_RemovesAndCountsTheEntry(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await RetentionRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(RetentionStage.OtherShortened);
        DisableTracking(run.Context);

        // Act
        var erased = await run.EraseRemainingAsync();

        // Assert
        var stored = await run.Journal.GetRetentionAsync(ScimJournalValues.RetentionRun.Other, TestCancellationToken);
        Assert.Equal((1, 1L), (erased, stored.PrivacyRemoved));
    }

    // WHY: Clearing the tracker matters as much as the default: a row the arrangement still tracks would hide a
    // read that does not ask for tracking.
    private static void DisableTracking(
        DbContext context
    )
    {
        context.ChangeTracker.Clear();
        context.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
    }
}
