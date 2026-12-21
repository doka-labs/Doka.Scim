namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string RemoveMembersPatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"remove","path":"members"}]}
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchGroup_JournalInsertRejectedByTheDatabase_Returns500ScimError(
        bool deferUntilCommit
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, group) = await CreateCommittedMembershipAsync(cancellationToken);
        await using var command = await RejectJournalCommitsAsync(deferUntilCommit, cancellationToken);

        // Act
        using var failed = await SendAsync(HttpMethod.Patch, group, CommitActor, RemoveMembersPatch, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        using var failure = await ReadAsync(failed, cancellationToken);
        Assert.Equal(
            "500",
            failure
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    failure
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());
    }

    // WHY: Rollback contract: the database rejects the journal insert, so neither side of the membership, nor the
    // journal, nor either version may change.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchGroup_JournalInsertRejectedByTheDatabase_KeepsBothSidesOfTheMembershipAndTheJournal(
        bool deferUntilCommit
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (user, group) = await CreateCommittedMembershipAsync(cancellationToken);
        var userPath = "Users/" + user;
        using var groupBefore = await SendAsync(HttpMethod.Get, group, CommitActor, cancellationToken);
        using var userBefore = await SendAsync(HttpMethod.Get, userPath, CommitActor, cancellationToken);
        if (groupBefore.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value groupBefore.Headers.ETag is missing.");
        }

        if (userBefore.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value userBefore.Headers.ETag is missing.");
        }

        var count = await CountJournalEntriesAsync(cancellationToken);
        await using var command = await RejectJournalCommitsAsync(deferUntilCommit, cancellationToken);

        // Act
        using var failed = await SendAsync(HttpMethod.Patch, group, CommitActor, RemoveMembersPatch, cancellationToken);

        // Assert
        Assert.Equal(count, await CountJournalEntriesAsync(cancellationToken));
        using var currentGroup = await SendAsync(HttpMethod.Get, group, CommitActor, cancellationToken);
        using var currentUser = await SendAsync(HttpMethod.Get, userPath, CommitActor, cancellationToken);
        Assert.Equal(groupBefore.Headers.ETag, currentGroup.Headers.ETag);
        Assert.Equal(userBefore.Headers.ETag, currentUser.Headers.ETag);
        using var groupBody = await ReadAsync(currentGroup, cancellationToken);
        using var userBody = await ReadAsync(currentUser, cancellationToken);
        Assert.Equal(
            user,
            Assert
                .Single(
                    groupBody
                        .RootElement
                        .GetProperty("members")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            group,
            "Groups/"
            + Assert
                .Single(
                    userBody
                        .RootElement
                        .GetProperty("groups")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchGroup_RetryAfterTheDatabaseAcceptsTheJournalAgain_RemovesTheMembership(
        bool deferUntilCommit
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (user, group) = await CreateCommittedMembershipAsync(cancellationToken);
        var userPath = "Users/" + user;
        using var userBefore = await SendAsync(HttpMethod.Get, userPath, CommitActor, cancellationToken);
        await using var command = await RejectJournalCommitsAsync(deferUntilCommit, cancellationToken);
        using var failed = await SendAsync(HttpMethod.Patch, group, CommitActor, RemoveMembersPatch, cancellationToken);
        command.CommandText = "DROP TRIGGER RejectJournalCommit";
        await command.ExecuteNonQueryAsync(cancellationToken);

        // Act
        using var retry = await SendAsync(HttpMethod.Patch, group, CommitActor, RemoveMembersPatch, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        using var changed = await RevalidateAsync(
            userPath,
            CommitActor,
            Assert.IsType<EntityTagHeaderValue>(userBefore.Headers.ETag, exactMatch: false),
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        using var changedBody = await ReadAsync(changed, cancellationToken);
        Assert.False(changedBody.RootElement.TryGetProperty("groups", out _));
    }

    private async Task<(string User, string Group)> CreateCommittedMembershipAsync(
        CancellationToken cancellationToken
    )
    {
        var user = await CreateUserAsync(CommitActor, "commit-member", cancellationToken);
        var group = await CreateGroupAsync(CommitActor, [user], cancellationToken);

        return (user, group);
    }

    private async Task<DbCommand> RejectJournalCommitsAsync(
        bool deferUntilCommit,
        CancellationToken cancellationToken
    )
    {
        var command = _connection.CreateCommand();
        var constraintTiming = deferUntilCommit
            ? "INITIALLY DEFERRED"
            : "INITIALLY IMMEDIATE";

        command.CommandText = $"""
            PRAGMA foreign_keys = ON;
            CREATE TABLE CommitParent (Id INTEGER PRIMARY KEY);
            CREATE TABLE CommitChild (ParentId INTEGER REFERENCES CommitParent(Id) DEFERRABLE {constraintTiming});
            CREATE TRIGGER RejectJournalCommit AFTER INSERT ON MyApp_ScimJournalEntries
            BEGIN INSERT INTO CommitChild VALUES (1); END;
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);

        return command;
    }
}
