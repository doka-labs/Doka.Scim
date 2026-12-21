namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    [Theory]
    [InlineData("resource")]
    [InlineData("membership")]
    [InlineData("create")]
    [InlineData("names")]
    public async Task PostBulk_IndependentPatchesOnAWriterWithAHostExtension_UpdatesBothInRequestOrder(
        string extension
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithExtensionAsync(extension, new StagedEffects(), cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var writes = RecordWrites(host);

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        AssertDeclinedPairRanSerially(host, writes);
        Assert.All(ids, id => Assert.Equal("updated", stored[id].DisplayName));
        Assert.All(ids, id => Assert.Equal(2, stored[id].Revision));
        Assert.Equal(4, journal);
    }

    [Fact]
    public async Task PostBulk_IndependentPatchesOnAWriterWithAResourceMapping_StagesBothEffectsInRequestOrder()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var effects = new StagedEffects();
        await using var host = await StartWithExtensionAsync("resource", effects, cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);

        // Assert
        Assert.Equal(ids, effects.Staged);
    }

    [Theory]
    [InlineData("membership")]
    [InlineData("create")]
    [InlineData("names")]
    public async Task PostBulk_IndependentPatchesOnAWriterWithAnotherHostExtension_StagesNoResourceEffect(
        string extension
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var effects = new StagedEffects();
        await using var host = await StartWithExtensionAsync(extension, effects, cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);

        // Assert
        Assert.Empty(effects.Staged);
    }

    private static Task<BulkHost> StartWithExtensionAsync(
        string extension,
        StagedEffects effects,
        CancellationToken cancellationToken
    ) => BulkHost.StartAsync(
        builder =>
        {
            _ = extension switch
            {
                "resource" => builder.Services.AddSingleton<IScimResourceMapping<HostContext>>(effects),
                "membership" => builder.Services.AddSingleton<IScimMembershipMapping<HostContext>>(effects),
                "create" => builder.Services.AddSingleton<IScimCreateMapping<HostContext>>(effects),
                _ => builder.Services.AddSingleton<IScimUserNamePreparation, HostNames>(),
            };
        },
        cancellationToken);

    [Fact]
    public async Task PostBulk_IndependentPatchesOnAWriterWithoutAnIsolationProof_UpdatesBothWithoutAskingTheHostLease()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(
            builder => builder.Services.AddScoped<IScimResourceService, PlainWriter>(),
            cancellationToken);

        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var writes = RecordWrites(host);

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        var order = writes.Events.ToArray();
        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        Assert.Equal(0, host.Isolation.LockRequests);
        Assert.Equal(0, host.Isolation.Attempts);
        Assert.Equal(s_serialOrder, order.Take(4));
        Assert.Equal(1, writes.DistinctCallers);
        Assert.All(ids, id => Assert.Equal("updated", stored[id].DisplayName));
        Assert.All(ids, id => Assert.Equal(2, stored[id].Revision));
    }

    [Fact]
    public async Task PostBulk_IndependentPatchesWhenTheHostDeclinesTheLease_UpdatesBothInRequestOrder()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.DeclineLock = true;
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var writes = RecordWrites(host);

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        AssertDeclinedPairRanSerially(host, writes);
        Assert.All(ids, id => Assert.Equal("updated", stored[id].DisplayName));
        Assert.All(ids, id => Assert.Equal(2, stored[id].Revision));
        Assert.Equal(4, journal);
    }

    [Fact]
    public async Task PostBulk_IndependentPatchesOnContextsSharingOneConnection_UpdatesBothInRequestOrder()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartOnOneConnectionAsync(cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var writes = RecordWrites(host);

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        AssertDeclinedPairRanSerially(host, writes);
        Assert.All(ids, id => Assert.Equal("updated", stored[id].DisplayName));
        Assert.All(ids, id => Assert.Equal(2, stored[id].Revision));
        Assert.Equal(4, journal);
    }

    [Fact]
    public async Task PostBulk_IndependentPatchesAfterTheHostReadThroughTheRequestContext_UpdatesBothInRequestOrder()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var filter = new RequestReadFilter();
        await using var host = await BulkHost.StartAsync(
            builder => builder.Services.AddSingleton<IStartupFilter>(filter),
            cancellationToken);

        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var writes = RecordWrites(host);
        filter.Enabled = true;

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        filter.Enabled = false;
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        AssertDeclinedPairRanSerially(host, writes);
        Assert.All(ids, id => Assert.Equal("updated", stored[id].DisplayName));
        Assert.All(ids, id => Assert.Equal(2, stored[id].Revision));
        Assert.Equal(4, journal);
    }
}
