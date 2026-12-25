namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_TwoWorkersDetectTheSameBlock_OpenOneIncident(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { AutomaticRecovery = false });

        line.Receiver.Outcome = new ScimTargetResult(ScimTargetOutcome.Permanent);
        var id = await line.CreateUserAsync("alice");
        await line
            .Worker()
            .DispatchAsync(TestCancellationToken);

        await line.DeleteUserAsync(id);

        // Act
        await Task.WhenAll(
            line
                .Worker(line.Open())
                .DispatchAsync(TestCancellationToken),
            line
                .Worker(line.Open())
                .DispatchAsync(TestCancellationToken));

        // Assert
        Assert.NotNull((await line.ReadRecoveryAsync()).IncidentId);
        Assert.Equal(
            1,
            await line
                .Db
                .Set<ScimNoticeRecord>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_SecondSensitiveEffectWithNotifyEach_ReportsItInTheSameIncident(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions
            {
                AutomaticRecovery = false,
                NotifyEachAffectedEffect = true,
            });

        var id = await line.ArrangeBlockedDeactivationAsync();
        await line.DeleteUserAsync(id);

        // Act
        await line.DispatchRepeatedlyAsync(2);

        // Assert
        Assert.Equal(
            [(ScimIncidentStage.Opened, 1L), (ScimIncidentStage.AdditionalImpact, 2L)],
            line
                .Notices
                .Items
                .Select(notice => (notice.Stage, notice.Affected.Sequence))
                .ToArray());

        Assert.Single(
            line
                .Notices
                .Items
                .Select(notice => notice.IncidentId)
                .Distinct()
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_SecondSensitiveEffectByDefault_ReportsOnlyTheOpening(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { AutomaticRecovery = false });

        var id = await line.ArrangeBlockedDeactivationAsync();
        await line.DeleteUserAsync(id);

        // Act
        await line.DispatchRepeatedlyAsync(2);

        // Assert
        Assert.Equal(
            ScimIncidentStage.Opened,
            Assert.Single(line.Notices.Items)
                .Stage);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_BlockedEffectsOfTwoResources_OpenTwoIncidents(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { AutomaticRecovery = false });

        await line.ArrangeBlockedDeactivationAsync();

        // Act
        await line.ArrangeBlockedDeactivationAsync("bob");

        // Assert
        Assert.Equal(
            2,
            line
                .Notices
                .Items
                .Select(notice => notice.IncidentId)
                .Distinct()
                .Count());
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_OpeningNoticeUnsentDuringAPolicyChange_SendsIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { AutomaticRecovery = false });

        line.Notices = new Notices { Accept = false };
        await line.ArrangeBlockedDeactivationAsync();
        var refused = Assert.Single(line.Notices.Items);
        line.Notices = new Notices();
        line.Clock.Advance(DeliveryLine.LongestDefaultDelay);
        var worker = await ChangePolicyAsync(line, line.Options with { PolicyRevision = "2" });

        // Act
        await worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(
            refused.NoticeId,
            Assert.Single(line.Notices.Items)
                .NoticeId);
    }

    [Theory]
    [DatabaseLines]
    public async Task AcknowledgeNoticeAsync_OpenIncident_NeitherClearsItNorApprovesTheClearance(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions
            {
                AutomaticRecovery = false,
                ManualClearance = true,
            });

        line.Notices = new Notices { Accept = false };
        await line.ArrangeBlockedDeactivationAsync();
        var notice = Assert.Single(line.Notices.Items);
        var worker = line.Worker();

        // Act
        var acknowledged = await worker.AcknowledgeNoticeAsync(
            Scope,
            notice.NoticeId,
            new Proof(),
            TestCancellationToken);

        // Assert
        var recovery = await line.ReadRecoveryAsync();
        Assert.Equal((true, null, null), (acknowledged, recovery.Finished, recovery.Cleared));
        Assert.False(await worker.ApproveClearanceAsync(Scope, notice.IncidentId, TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_IncidentSinkRefusesTheNotice_LogsTheSubjectOfTheNotice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { AutomaticRecovery = false });

        line.Notices = new Notices { Accept = false };

        // Act
        await line.ArrangeBlockedDeactivationAsync();

        // Assert
        var notice = Assert.Single(line.Notices.Items);
        var text = Assert.Single(line.Log.Texts(1120));
        Assert.Contains(notice.IncidentId, text, StringComparison.Ordinal);
        Assert.Contains(notice.Affected.MessageId, text, StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadNoticesAsync_RefusedNotice_ReportsItsAttemptsAndItsNextAttempt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { AutomaticRecovery = false });

        line.Notices = new Notices { Accept = false };
        await line.ArrangeBlockedDeactivationAsync();
        var incident = Assert.Single(line.Notices.Items)
            .IncidentId;

        // Act
        var deliveries = await line
            .Worker()
            .ReadNoticesAsync(Scope, incident, new Proof(), TestCancellationToken);

        // Assert
        var delivery = Assert.Single(deliveries);
        Assert.Equal((1, null), (delivery.Attempts, delivery.Accepted));
        Assert.True(delivery.NextAttempt > line.Clock.GetUtcNow());
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RestartAfterARefusedAllClear_SendsTheSameNoticeAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        line.Notices = new Notices { Accept = false };
        await line.ArrangeBlockedDeactivationAsync();
        line.Clock.Advance(DeliveryLine.LongestDefaultDelay);
        await line.DispatchRepeatedlyAsync(1);
        var incident = line.Notices.Items[0].IncidentId;
        line.Notices = new Notices();

        // Act
        // WHY: The refused opening notice precedes the all-clear, so a new process sends them in two passes.
        for (var pass = 1; pass <= 2; pass++)
        {
            await line
                .Worker(line.Open())
                .DispatchAsync(TestCancellationToken);
        }

        // Assert
        var deliveries = await line
            .Worker()
            .ReadNoticesAsync(Scope, incident, new Proof(), TestCancellationToken);

        Assert.Equal(
            [ScimIncidentStage.Opened, ScimIncidentStage.Cleared],
            line
                .Notices
                .Items
                .Select(notice => notice.Stage)
                .ToArray());

        Assert.All(deliveries, delivery => Assert.NotNull(delivery.Accepted));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_StopAfterTheSinkAcceptedTheAllClear_RepeatsTheSameNotice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await line.ArrangeBlockedDeactivationAsync();
        using var process = CancellationTokenSource.CreateLinkedTokenSource(TestCancellationToken);
        var stopping = new StoppingSink(process);
        var stopped = await Record.ExceptionAsync(() => line
            .Worker(line.Open(), stopping)
            .DispatchAsync(process.Token));

        Assert.IsType<OperationCanceledException>(stopped, exactMatch: false);
        line.Notices = new Notices();
        line.Clock.Advance(line.Options.Lease);

        // Act
        await line
            .Worker(line.Open())
            .DispatchAsync(TestCancellationToken);

        // Assert
        var repeated = Assert.Single(line.Notices.Items);
        Assert.Equal((ScimIncidentStage.Cleared, stopping.Accepted), (repeated.Stage, repeated.NoticeId));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_IncidentOpened_SendsNoSourceValueInTheNotice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);

        // Act
        await line.ArrangeBlockedDeactivationAsync("confidential-name");

        // Assert
        Assert.DoesNotContain(
            "confidential-name",
            JsonSerializer.Serialize(Assert.Single(line.Notices.Items)),
            StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadNoticesAsync_IncidentOfAnotherTenant_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { AutomaticRecovery = false });

        await line.ArrangeBlockedDeactivationAsync();
        line.Profile = new ScimDeliveryProfile(
            "other-tenant",
            "idp",
            "app",
            "account",
            1,
            ScimIdentityResourceTypes.User,
            [new ScimFilterPath(null, "active", null)]);

        var foreign = new ScimProvisioningScope("other-tenant", Scope.SourceId, Scope.ActorId);
        await line
            .Sandbox
            .Store(line.Db, line.Profile)
            .CreateUserAsync(foreign, new ScimUserCreate("alice", Active: false), TestCancellationToken);

        var worker = line.Worker();
        await worker.DispatchAsync(TestCancellationToken);
        var incidents = line
            .Notices
            .Items
            .Select(notice => (notice.Affected.Tenant, notice.IncidentId))
            .ToArray();

        // Act
        var notices = await worker.ReadNoticesAsync(
            foreign,
            incidents[0].IncidentId,
            new Proof(),
            TestCancellationToken);

        // Assert
        Assert.Equal(
            ["tenant", "other-tenant"],
            incidents
                .Select(incident => incident.Tenant)
                .ToArray());

        Assert.NotEqual(incidents[0].IncidentId, incidents[1].IncidentId);
        Assert.Empty(notices);
    }

    /// <summary>Accepts a notice in a process that ends before the acceptance is stored.</summary>
    private sealed class StoppingSink : IScimIncidentSink
    {
        private readonly CancellationTokenSource _process;

        internal StoppingSink(
            CancellationTokenSource process
        )
        {
            _process = process;
        }

        internal string? Accepted { get; private set; }

        public async Task<bool> NotifyAsync(
            ScimIncidentNotice notice,
            CancellationToken cancellationToken
        )
        {
            Accepted = notice.NoticeId;
            await _process.CancelAsync();

            return true;
        }
    }
}
