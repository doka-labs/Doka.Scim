namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionHostSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_SecondSourceAfterTheActiveLeader_LeavesTheAccountEffective(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var leader = await Leader.StartAsync(Server, databaseLevel, efLevel);
        await leader.ArrangeAsync(LeaderStage.LeaderCreated);

        // Act
        await leader.CreateSecondAsync();

        // Assert
        Assert.True((await ReadAccountAsync(leader.Options)).Effective);
    }

    [Theory]
    [DatabaseLines(1, false, true)]
    [DatabaseLines(2, false, false)]
    [DatabaseLines(3, false, false)]
    [DatabaseLines(4, true, true)]
    [DatabaseLines(5, true, true)]
    public async Task ReplaceAsync_StatusChangeOfOneSource_ProjectsTheLeadersActivationAndEachSourcesReader(
        int databaseLevel,
        int efLevel,
        int step,
        bool effective,
        bool reader
    )
    {
        // Arrange
        await using var leader = await Leader.StartAsync(Server, databaseLevel, efLevel);
        await leader.ArrangeAsync(LeaderStage.MembersSet);
        for (var prior = 1; prior < step; prior++)
        {
            await leader.ChangeStatusAsync(prior);
        }

        // Act
        await leader.ChangeStatusAsync(step);

        // Assert
        var account = await ReadAccountAsync(leader.Options);
        Assert.Equal((effective, reader, true), (account.Effective, account.ScimReader, account.LocalGrant));
        Assert.Equal(
            new[] { leader.OwnerReaders, leader.CsvReaders }.Order(StringComparer.Ordinal),
            await ReadOriginsAsync(leader.Options));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_MemberOfAnUnmappedGroup_WritesNoAccountEventAndNoRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var leader = await Leader.StartAsync(Server, databaseLevel, efLevel);
        await leader.ArrangeAsync(LeaderStage.StatusChanged);
        var events = await CountEventsAsync(leader.Options);

        // Act
        await leader.SetMembersAsync(ScimAccountProjectionHostValues.Leader.Lead, leader.Unrelated, leader.FirstId);

        // Assert
        Assert.Equal(events, await CountEventsAsync(leader.Options));
        Assert.Equal(2, (await ReadOriginsAsync(leader.Options)).Length);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_LeaderOmitsTheDisplayNameUnderALocalOverride_KeepsTheManualName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var leader = await Leader.StartAsync(Server, databaseLevel, efLevel);
        await leader.ArrangeAsync(LeaderStage.OverrideSet);

        // Act
        var authoritative = await leader.ReplaceWithoutDisplayNameAsync();

        // Assert
        Assert.False(authoritative.Resource.TryGetProperty("displayName", out _));
        Assert.Equal("manual", (await ReadAccountAsync(leader.Options)).Name);
    }

    [Theory]
    [DatabaseLines]
    public async Task SetProfileOverrideAsync_Cleared_RestoresTheKeptLeaderValueWithoutTouchingTheUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var leader = await Leader.StartAsync(Server, databaseLevel, efLevel);
        await leader.ArrangeAsync(LeaderStage.AuthoritativeReplaced);

        // Act
        await leader.SetOverrideAsync(default);

        // Assert
        Assert.Equal("owner display", (await ReadAccountAsync(leader.Options)).Name);
        var user = await leader.Store.GetAsync(
            ScimAccountProjectionHostValues.Leader.Lead,
            ScimIdentityResourceTypes.User,
            leader.FirstId,
            TestCancellationToken);

        Assert.NotNull(user);
        Assert.Equal(leader.AuthoritativeRevision, user.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_Leader_LeavesTheUserOfTheOtherSourceActive(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var leader = await Leader.StartAsync(Server, databaseLevel, efLevel);
        await leader.ArrangeAsync(LeaderStage.OverrideCleared);

        // Act
        await leader.Store.DeleteAsync(
            ScimAccountProjectionHostValues.Leader.Lead,
            ScimIdentityResourceTypes.User,
            leader.FirstId,
            null,
            TestCancellationToken);

        // Assert
        await using var reload = new AccountsDb(leader.Options);
        var read = new EfScimStore<AccountsDb>(reload, new ScimUserNamePreparation(), TimeProvider.System, []);
        var other = await read.GetAsync(
            ScimAccountProjectionHostValues.Leader.Csv,
            ScimIdentityResourceTypes.User,
            leader.SecondId,
            TestCancellationToken);

        Assert.NotNull(other);
        Assert.True(
            other
                .Resource
                .GetProperty("active")
                .GetBoolean());
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_Leader_DeactivatesTheAccountButKeepsLocalRightsTheOtherReaderAndTheKeptName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var leader = await Leader.StartAsync(Server, databaseLevel, efLevel);
        await leader.ArrangeAsync(LeaderStage.OverrideCleared);

        // Act
        await leader.Store.DeleteAsync(
            ScimAccountProjectionHostValues.Leader.Lead,
            ScimIdentityResourceTypes.User,
            leader.FirstId,
            null,
            TestCancellationToken);

        // Assert
        var saved = await ReadAccountAsync(leader.Options);
        Assert.Equal(
            (false, true, true, "owner display"),
            (saved.Effective, saved.LocalGrant, saved.ScimReader, saved.Name));

        Assert.Equal([leader.CsvReaders], await ReadOriginsAsync(leader.Options));
    }
}
