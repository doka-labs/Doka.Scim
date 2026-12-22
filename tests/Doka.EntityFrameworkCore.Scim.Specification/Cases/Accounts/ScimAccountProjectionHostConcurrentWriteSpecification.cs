namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class
    ScimAccountProjectionHostConcurrentWriteSpecification<TServer> : ScimAccountProjectionHostSpecification<TServer>
    where TServer : IScimConcurrentWriteServer
{
    // WHY: The membership save of the second replacement waits on the locks of the first on SQL Server, and the
    // serializable unit there reads the committed state instead of a snapshot from before the wait. The second
    // replacement therefore succeeds as it would after the first, and the race has no loser.
    private const string SerialOnSqlServer = "SQL Server runs the two replacements one after the other.";

    protected ScimAccountProjectionHostConcurrentWriteSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task PutGroup_ConcurrentReplacementsOnSqlServer_SucceedAndRecordBothRightsAsInSeries(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartProjectionHostAsync(databaseLevel, efLevel, cancellationToken);
        Assert.SkipUnless(host.Engine == "sqlserver", "Only SQL Server runs the two replacements one after the other.");

        // Act
        var race = await host.RaceGroupReplacementsAsync(cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (race.Owner.Status, race.Csv.Status));
        Assert.Equal(race.InitialEvents + 2, await host.CountAccountEventsAsync(cancellationToken));
        Assert.Equal(
            host.Groups.Values.Order(StringComparer.Ordinal),
            (await host.ReadRightGroupsAsync(cancellationToken)).Order(StringComparer.Ordinal));
    }

    [Theory]
    [DatabaseLines]
    public async Task PutGroup_ConcurrentReplacementsFromTwoSources_LetOneSucceed(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartProjectionHostAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var race = await host.RaceGroupReplacementsAsync(cancellationToken);

        // Assert
        Assert.Contains(HttpStatusCode.OK, new[] { race.Owner.Status, race.Csv.Status });
    }

    [Theory]
    [DatabaseLines]
    public async Task PutGroup_ConcurrentReplacementsFromTwoSources_AnswerTheOtherWithARetryableScimError(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartProjectionHostAsync(databaseLevel, efLevel, cancellationToken);
        Assert.SkipWhen(host.Engine == "sqlserver", SerialOnSqlServer);

        // Act
        var race = await host.RaceGroupReplacementsAsync(cancellationToken);

        // Assert
        var failure = race.Loser;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failure.Status);
        Assert.Equal("application/scim+json", failure.MediaType);
        using var error = JsonDocument.Parse(failure.Body);
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    error
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            "503",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "The provisioning inventory is busy.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task PutGroup_ConcurrentReplacementsFromTwoSources_ReturnOnlyTheWinnerMember(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartProjectionHostAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var race = await host.RaceGroupReplacementsAsync(cancellationToken);

        // Assert
        using var successful = JsonDocument.Parse(race.Winner.Body);
        Assert.Equal(
            host.Users[race.WinnerSource],
            Assert
                .Single(
                    successful
                        .RootElement
                        .GetProperty("members")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task GetGroup_LoserOfTheConcurrentReplacement_KeepsItsValidator(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartProjectionHostAsync(databaseLevel, efLevel, cancellationToken);
        Assert.SkipWhen(host.Engine == "sqlserver", SerialOnSqlServer);
        var race = await host.RaceGroupReplacementsAsync(cancellationToken);

        // Act
        using var rolledBack = await host.SendAsync(
            HttpMethod.Get,
            race.LoserSource,
            "Groups/" + host.Groups[race.LoserSource],
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, rolledBack.StatusCode);
        Assert.Equal(host.Tags[race.LoserSource], rolledBack.Headers.ETag?.ToString());
    }

    [Theory]
    [DatabaseLines]
    public async Task PutGroup_ConcurrentReplacementsFromTwoSources_RecordOnlyTheWinnerRightAndEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartProjectionHostAsync(databaseLevel, efLevel, cancellationToken);
        Assert.SkipWhen(host.Engine == "sqlserver", SerialOnSqlServer);

        // Act
        var race = await host.RaceGroupReplacementsAsync(cancellationToken);

        // Assert
        Assert.Equal(host.Groups[race.WinnerSource], Assert.Single(await host.ReadRightGroupsAsync(cancellationToken)));
        Assert.Equal(race.InitialEvents + 1, await host.CountAccountEventsAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PutGroup_RetriedLoser_Returns200WithTheNewVersionAsValidatorAndInItsBody(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartProjectionHostAsync(databaseLevel, efLevel, cancellationToken);
        Assert.SkipWhen(host.Engine == "sqlserver", SerialOnSqlServer);
        var race = await host.RaceGroupReplacementsAsync(cancellationToken);

        // Act
        var retried = await host.RetryLoserAsync(race, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, retried.Status);
        using var updated = await host.SendAsync(
            HttpMethod.Get,
            race.LoserSource,
            "Groups/" + host.Groups[race.LoserSource],
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.NotNull(updated.Headers.ETag);
        Assert.NotEqual(host.Tags[race.LoserSource], updated.Headers.ETag.ToString());
        Assert.Equal(updated.Headers.ETag.ToString(), retried.Tag);
        using var retryBody = JsonDocument.Parse(retried.Body);
        Assert.Equal(
            updated.Headers.ETag.ToString(),
            retryBody
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task GetGroup_WinnerAfterTheRetry_HasTheVersionItsResponseReported(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartProjectionHostAsync(databaseLevel, efLevel, cancellationToken);
        var race = await host.RaceGroupReplacementsAsync(cancellationToken);
        await host.RetryLoserAsync(race, cancellationToken);

        // Act
        using var unchanged = await host.SendAsync(
            HttpMethod.Get,
            race.WinnerSource,
            "Groups/" + host.Groups[race.WinnerSource],
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, unchanged.StatusCode);
        using var successful = JsonDocument.Parse(race.Winner.Body);
        Assert.Equal(
            successful
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString(),
            unchanged.Headers.ETag?.ToString());

        Assert.Equal(unchanged.Headers.ETag?.ToString(), race.Winner.Tag);
    }

    [Theory]
    [DatabaseLines]
    public async Task PutGroup_RetriedLoser_RecordsBothRightsAndGrantsTheReader(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartProjectionHostAsync(databaseLevel, efLevel, cancellationToken);
        var race = await host.RaceGroupReplacementsAsync(cancellationToken);

        // Act
        await host.RetryLoserAsync(race, cancellationToken);

        // Assert
        Assert.Equal(race.InitialEvents + 2, await host.CountAccountEventsAsync(cancellationToken));
        Assert.Equal(
            host.Groups.Values.Order(StringComparer.Ordinal),
            (await host.ReadRightGroupsAsync(cancellationToken)).Order(StringComparer.Ordinal));

        var account = await host.ReadAccountAsync(cancellationToken);
        Assert.True(account.LocalGrant);
        Assert.True(account.ScimReader);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchGroup_OwnerMemberRemoved_KeepsTheReaderThroughTheCsvRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartProjectionHostAsync(databaseLevel, efLevel, cancellationToken);
        await host.RetryLoserAsync(await host.RaceGroupReplacementsAsync(cancellationToken), cancellationToken);

        // Act
        using var removed = await host.RemoveMemberAsync("owner", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.False(await host.HasMembersAsync("owner", cancellationToken));
        var account = await host.ReadAccountAsync(cancellationToken);
        Assert.True(account.LocalGrant);
        Assert.True(account.ScimReader);
        Assert.Equal(host.Groups["csv"], Assert.Single(await host.ReadRightGroupsAsync(cancellationToken)));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchGroup_LastMemberRemoved_RevokesTheReaderButKeepsTheLocalGrant(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartProjectionHostAsync(databaseLevel, efLevel, cancellationToken);
        await host.RetryLoserAsync(await host.RaceGroupReplacementsAsync(cancellationToken), cancellationToken);
        using var ownerRemoved = await host.RemoveMemberAsync("owner", cancellationToken);
        RequireOutcome(HttpStatusCode.OK, ownerRemoved.StatusCode);

        // Act
        using var removed = await host.RemoveMemberAsync("csv", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.False(await host.HasMembersAsync("csv", cancellationToken));
        var account = await host.ReadAccountAsync(cancellationToken);
        Assert.True(account.LocalGrant);
        Assert.False(account.ScimReader);
        Assert.Empty(await host.ReadRightGroupsAsync(cancellationToken));
    }

    /// <summary>Throws when an arranged step did not end with the expected outcome.</summary>
    private static void RequireOutcome<T>(
        T expected,
        T actual
    )
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException(
                "The arranged step ended with " + actual + " instead of " + expected + ".");
        }
    }
}
