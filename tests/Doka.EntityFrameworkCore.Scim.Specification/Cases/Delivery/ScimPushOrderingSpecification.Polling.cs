namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPushOrderingSpecification<TServer>
{
    [Fact]
    public void Read_AcknowledgmentWithARepeatedId_KeepsEachIdOnce()
    {
        // Act
        var acknowledged = ScimPushOrderingValues.PushLab.Acknowledgment.Acknowledged;

        // Assert
        Assert.Equal(129, acknowledged.Length);
    }

    [Theory]
    [DatabaseLines]
    public async Task EvidenceAsync_ProvedItemAfterCleaningTheHistory_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangePurgedAsync();

        // Act
        var evidence = await lab.History.EvidenceAsync(
            ScimPushOrderingValues.PushLab.Feed,
            false,
            ScimPushOrderingValues.PushLab.Dependent.Id,
            TimeSpan.FromDays(90),
            cancellationToken);

        // Assert
        Assert.Null(evidence);
    }

    [Theory]
    [DatabaseLines]
    public async Task EvidenceAsync_UnconfirmedFirstItemAfterCleaningTheHistory_ReturnsItsEvidence(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangePurgedAsync();

        // Act
        var evidence = await lab.History.EvidenceAsync(
            ScimPushOrderingValues.PushLab.Feed,
            false,
            ScimPushOrderingValues.PushLab.First.Id,
            TimeSpan.FromDays(90),
            cancellationToken);

        // Assert
        Assert.NotNull(evidence);
    }

    [Theory]
    [DatabaseLines]
    public async Task PollAsync_ItemOfALaterDisclosureRevision_ReturnsOnlyItsOriginalValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeLaterStagedAsync();

        // Act
        var page = await lab.PollOriginalAsync();

        // Assert
        Assert.Equal(
            "original",
            Assert.Single(page.Sets)
                .Value);

        Assert.False(page.MoreAvailable);
    }

    [Theory]
    [DatabaseLines]
    public async Task EvidenceAsync_PolledItem_IsNotAcknowledged(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeLaterPolledAsync();

        // Act
        var evidence = await lab.History.EvidenceAsync(
            ScimPushOrderingValues.PushLab.Current,
            false,
            ScimPushOrderingValues.PushLab.Received.Id,
            TimeSpan.FromDays(90),
            cancellationToken);

        // Assert
        Assert.NotNull(evidence);
        Assert.Null(evidence.Acknowledged);
    }

    [Theory]
    [DatabaseLines]
    public async Task PollAsync_ReceivedAndCaseDistinctItems_ReturnsBoth(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangePairStagedAsync();

        // Act
        var pair = await lab.PollPairAsync();

        // Assert
        Assert.Equal(2, pair.Sets.Count);
    }

    [Theory]
    [DatabaseLines]
    public async Task ConfirmAsync_Acknowledgment_ReadsTheDeliveriesTwiceWithoutTheirContent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangePairPolledAsync();
        var observer = new ScimQueryObserver();

        // Act
        await lab.ConfirmObservedAsync(observer);

        // Assert
        var reads = observer
            .Reads
            .Where(sql => sql.Contains("ScimSecurityEventDeliveries", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        Assert.Equal(2, reads.Length);
        Assert.All(reads, sql => Assert.DoesNotContain("Content", sql, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [DatabaseLines]
    public async Task PollAsync_AfterTheConfirmation_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeConfirmedAsync();

        // Act
        var after = await lab.PollPairAsync();

        // Assert
        Assert.Empty(after.Sets);
    }

    [Theory]
    [DatabaseLines]
    public async Task EvidenceAsync_ItemReportedAsAnError_IsNotAcknowledged(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeConfirmedAsync();

        // Act
        var evidence = await lab.History.EvidenceAsync(
            ScimPushOrderingValues.PushLab.Current,
            false,
            "LATER",
            TimeSpan.FromDays(90),
            cancellationToken);

        // Assert
        Assert.NotNull(evidence);
        Assert.Null(evidence.Acknowledged);
    }
}
