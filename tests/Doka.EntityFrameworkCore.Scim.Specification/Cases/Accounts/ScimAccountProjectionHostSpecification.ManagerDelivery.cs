namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionHostSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ManagerChangesBeforeTheDispatch_LeaveTheTargetAccountUntouched(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var managers = await Managers.StartAsync(Server, databaseLevel, efLevel);
        await managers.ArrangeAsync(ManagerStage.RelatedB);

        // Act
        await managers.RenameAsync(managers.A, "lead-a", "Changed A");

        // Assert
        Assert.Equal(new TargetView(null, 0, "local"), await managers.ObserveAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_FirstCommittedRelationship_AppliesTheManagerNameOfThatCommit(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var managers = await Managers.StartAsync(Server, databaseLevel, efLevel);
        await managers.ArrangeAsync(ManagerStage.AChanged);

        // Act
        var progress = await managers.Worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal(new TargetView("Original A", 1, "local"), await managers.ObserveAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_FirstCommittedRelationship_HandsTheRecipientOnlyTheNameOfTheBoundAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var managers = await Managers.StartAsync(Server, databaseLevel, efLevel);
        await managers.ArrangeAsync(ManagerStage.AChanged);

        // Act
        await managers.Worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal([new AppliedManager("account", "birth", "Name", 0)], managers.Recipient.Applied);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_SecondCommittedRelationship_AppliesTheManagerNameOfThatCommit(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var managers = await Managers.StartAsync(Server, databaseLevel, efLevel);
        await managers.ArrangeAsync(ManagerStage.DeliveredA);

        // Act
        var progress = await managers.Worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal(new TargetView("Original B", 2, "local"), await managers.ObserveAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_AfterTheManagerChanged_LeavesTheTargetUntilTheNextDispatch(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var managers = await Managers.StartAsync(Server, databaseLevel, efLevel);
        await managers.ArrangeAsync(ManagerStage.BChanged);

        // Act
        await managers.ReconcileAsync();

        // Assert
        Assert.Equal(new TargetView("Original B", 2, "local"), await managers.ObserveAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_AfterTheReconciliation_AppliesTheChangedManagerName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var managers = await Managers.StartAsync(Server, databaseLevel, efLevel);
        await managers.ArrangeAsync(ManagerStage.Reconciled);

        // Act
        var progress = await managers.Worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal(new TargetView("Changed B", 3, "local"), await managers.ObserveAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ManagerOfAnotherSource_ClearsTheManagerName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var managers = await Managers.StartAsync(Server, databaseLevel, efLevel);
        await managers.ArrangeAsync(ManagerStage.RelatedForeign);

        // Act
        var progress = await managers.Worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal(new TargetView(null, 4, "local"), await managers.ObserveAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_EveryRelationship_ReleasesBothAuthorizedManagersWithoutExposingTheirNames(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var managers = await Managers.StartAsync(Server, databaseLevel, efLevel);
        await managers.ArrangeAsync(ManagerStage.RelatedForeign);

        // Act
        await managers.Worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Contains(managers.A, managers.Capture.Released);
        Assert.Contains(managers.B, managers.Capture.Released);
        Assert.NotEmpty(managers.Capture.SourceImages);
        Assert.All(
            managers.Capture.SourceImages.SelectMany(ManagersOf),
            manager => Assert.False(manager.TryGetProperty("displayName", out _)));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_EveryDeliveryDone_ReportsIdle(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var managers = await Managers.StartAsync(Server, databaseLevel, efLevel);
        await managers.ArrangeAsync(ManagerStage.DeliveredForeign);

        // Act
        var progress = await managers.Worker.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Idle, progress);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_EmployeeWithAManagerOfAnotherSource_OmitsTheManagerDisplayName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var managers = await Managers.StartAsync(Server, databaseLevel, efLevel);
        await managers.ArrangeAsync(ManagerStage.DeliveredForeign);

        // Act
        var read = await managers.Store.GetAsync(
            managers.Authorized,
            ScimIdentityResourceTypes.User,
            managers.Employee,
            TestCancellationToken);

        // Assert
        Assert.NotNull(read);
        Assert.False(
            read
                .Resource
                .GetProperty(ScimIdentitySchemas.EnterpriseUser.Id)
                .GetProperty("manager")
                .TryGetProperty("displayName", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_EveryManagerRelationship_JournalsNoManagerName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var managers = await Managers.StartAsync(Server, databaseLevel, efLevel);
        await managers.ArrangeAsync(ManagerStage.DeliveredChanged);

        // Act
        await managers.RelateAsync(managers.Foreign);

        // Assert
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable AccessToDisposedClosure
        var journals = await managers
            .Db
            .Set<ScimJournalEntry>()
            .Where(row => row.ResourceId == managers.Employee)
            .AsNoTracking()
            .ToListAsync(TestCancellationToken);

        // ReSharper restore AccessToDisposedClosure

        Assert.Equal(4, journals.Count);
        Assert.All(
            journals.Select(row => row.ReleasedValues ?? string.Empty),
            values =>
            {
                Assert.DoesNotContain("Original A", values, StringComparison.Ordinal);
                Assert.DoesNotContain("Original B", values, StringComparison.Ordinal);
                Assert.DoesNotContain("Other source", values, StringComparison.Ordinal);
            });
    }

    /// <summary>Gets the manager object of a captured user image, when the image carries one.</summary>
    private static IEnumerable<JsonElement> ManagersOf(
        JsonElement image
    ) => image.TryGetProperty(ScimIdentitySchemas.EnterpriseUser.Id, out var fields)
        && fields.TryGetProperty("manager", out var manager)
            ? [manager]
            : [];
}
