using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionHostSpecification<TServer>
{
    private const string HostRejection = "Rejected by host after staging the nested grant.";

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_NestedGrantAcrossTwoBatches_HandsTheHostEveryNestedMemberAsAnIndirectContribution(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var nested = await Nested.StartAsync(Server, databaseLevel, efLevel);
        List<ScimAccountProjection> observed = [];
        nested.Host.AfterApply = observed.Add;

        // Act
        await nested.SetParentAsync(nested.Store, [nested.Child]);

        // Assert
        var contributions = observed
            .Select(projection => Assert.Single(projection.Contributions))
            .ToArray();

        Assert.Equal(
            nested.Users.Order(StringComparer.Ordinal),
            contributions
                .Select(row => row.UserId)
                .Order(StringComparer.Ordinal));

        Assert.All(contributions, row => Assert.Equal((nested.Parent, false), (row.GroupId, row.Direct)));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_HostRejectsTheNestedGrant_ThrowsTheHostError(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var nested = await Nested.StartAsync(Server, databaseLevel, efLevel);
        nested.Host.AfterApply = _ => throw new InvalidOperationException(HostRejection);

        // Act
        var error = await Record.ExceptionAsync(() => nested.SetParentAsync(nested.Store, [nested.Child]));

        // Assert
        Assert.Equal(
            HostRejection,
            Assert.IsType<InvalidOperationException>(error)
                .Message);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_HostRejectsTheNestedGrant_RollsBackTheGroupTheJournalTheEventsAndTheRights(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var nested = await Nested.StartAsync(Server, databaseLevel, efLevel);
        nested.Host.AfterApply = _ => throw new InvalidOperationException(HostRejection);

        // Act
        _ = await Record.ExceptionAsync(() => nested.SetParentAsync(nested.Store, [nested.Child]));

        // Assert
        await using var verify = new AccountsDb(nested.Options);
        var rolledBack = await nested.ReadParentAsync(verify);
        Assert.Equal(nested.OriginalRevision, rolledBack.Revision);
        Assert.Equal(nested.OriginalResource, rolledBack.Resource.GetRawText());
        Assert.Equal(
            nested.Journal,
            await verify
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            nested.Events,
            await verify
                .Set<ScimAccountEvent>()
                .CountAsync(TestCancellationToken));

        Assert.Empty(await ReadOriginsAsync(nested.Options));
        Assert.False((await ReadAccountAsync(nested.Options)).ScimReader);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_SameContextAfterAHostRejection_RequiresANewHostContext(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var nested = await Nested.StartAsync(Server, databaseLevel, efLevel);
        await nested.ArrangeAsync(NestedStage.Rejected);

        // Act
        var error = await Record.ExceptionAsync(() => nested.SetParentAsync(nested.Store, [nested.Child]));

        // Assert
        Assert.Contains(
            "new host context",
            Assert.IsType<InvalidOperationException>(error)
                .Message,
            StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_RetryInANewContext_GrantsEveryNestedMemberOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var nested = await Nested.StartAsync(Server, databaseLevel, efLevel);
        await nested.ArrangeAsync(NestedStage.Quarantined);
        nested.Host.AfterApply = null;

        // Act
        await nested.SetParentAsync(nested.Retry, [nested.Child]);

        // Assert
        Assert.Equal(129, (await ReadOriginsAsync(nested.Options)).Length);
        Assert.Equal(nested.Events + nested.Users.Count, await CountEventsAsync(nested.Options));
        await using var verify = new AccountsDb(nested.Options);
        var committed = await nested.ReadParentAsync(verify);
        Assert.Equal(
            nested.Child,
            Assert
                .Single(
                    committed
                        .Resource
                        .GetProperty("members")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());

        var account = await ReadAccountAsync(nested.Options);
        Assert.Equal((true, true), (account.LocalGrant, account.ScimReader));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_ChildWhileASiblingNestsTheSameMembers_KeepsTheIndirectRightsWithoutAnEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var nested = await Nested.StartAsync(Server, databaseLevel, efLevel);
        await nested.ArrangeAsync(NestedStage.SiblingLinked);

        // Act
        await nested.Retry.DeleteAsync(
            ScimAccountProjectionHostValues.Nested.Scope,
            ScimIdentityResourceTypes.Group,
            nested.Child,
            null,
            TestCancellationToken);

        // Assert
        var retained = await nested.ReadRightsAsync();
        Assert.Equal(
            nested.Users.Order(StringComparer.Ordinal),
            retained
                .Select(row => row.UserId)
                .Order(StringComparer.Ordinal));

        Assert.All(retained, row => Assert.Equal((nested.Parent, false), (row.GroupId, row.Direct)));
        Assert.Equal(nested.Events + nested.Users.Count, await CountEventsAsync(nested.Options));
        Assert.True((await ReadAccountAsync(nested.Options)).ScimReader);
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task ReplaceAsync_MemberAlsoAddedOrRemovedDirectly_ChangesOnlyTheOriginOfItsContribution(
        int databaseLevel,
        int efLevel,
        bool direct
    )
    {
        // Arrange
        await using var nested = await Nested.StartAsync(Server, databaseLevel, efLevel);
        await nested.ArrangeAsync(
            direct
                ? NestedStage.ChildDeleted
                : NestedStage.DirectAdded);

        var revision = await nested.MaxTargetRevisionAsync();
        List<ScimAccountProjection> observed = [];
        nested.Host.AfterApply = observed.Add;

        // Act
        await nested.SetParentAsync(nested.Retry, nested.ParentMembers(direct));

        // Assert
        var effect = Assert.Single(observed);
        Assert.Equal(revision + 1, effect.TargetRevision);
        Assert.Empty(effect.AddProviderRights);
        Assert.Empty(effect.RemoveProviderRights);
        var origin = Assert.Single(effect.Contributions);
        Assert.Equal(nested.Users[0], origin.UserId);
        Assert.Equal(
            (ScimAccountProjectionHostValues.Nested.Scope.SourceId, nested.Parent, "parent-grant", "reader", direct),
            (origin.Source, origin.GroupId, origin.MappingId, origin.Right, origin.Direct));

        await using var verify = new AccountsDb(nested.Options);
        var receipt = await verify
            .Set<ScimAccountEvent>()
            .AsNoTracking()
            .SingleAsync(row => row.OperationId == effect.OperationId, TestCancellationToken);

        Assert.Equal(
            (ScimAccountProjectionHostValues.Nested.Scope.ActorId, "membership", revision + 1),
            (receipt.Actor, receipt.Reason, receipt.TargetRevision));

        var journal = await verify
            .Set<ScimJournalEntry>()
            .Where(row => row.OperationId == effect.OperationId)
            .Select(row => row.ResourceId)
            .ToArrayAsync(TestCancellationToken);

        Assert.Contains(nested.Parent, journal);
        Assert.Contains(nested.Users[0], journal);
        Assert.True((await ReadAccountAsync(nested.Options)).ScimReader);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_LastNestedGroup_RemovesEveryRightAndTheReaderButKeepsLocalRights(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var nested = await Nested.StartAsync(Server, databaseLevel, efLevel);
        await nested.ArrangeAsync(NestedStage.DirectRemoved);

        // Act
        await nested.Retry.DeleteAsync(
            ScimAccountProjectionHostValues.Nested.Scope,
            ScimIdentityResourceTypes.Group,
            nested.Sibling,
            null,
            TestCancellationToken);

        // Assert
        Assert.Empty(await ReadOriginsAsync(nested.Options));
        Assert.Equal(nested.Events + 2 * nested.Users.Count + 2, await CountEventsAsync(nested.Options));
        var account = await ReadAccountAsync(nested.Options);
        Assert.Equal((false, true), (account.ScimReader, account.LocalGrant));
    }
}
