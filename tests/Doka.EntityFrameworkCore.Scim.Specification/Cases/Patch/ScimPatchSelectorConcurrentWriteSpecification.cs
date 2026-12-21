namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract class ScimPatchSelectorConcurrentWriteSpecification<TServer> : ScimPatchSelectorSpecification<TServer>
    where TServer : IScimConcurrentWriteServer
{
    protected ScimPatchSelectorConcurrentWriteSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_SelectorWriteBehindAnotherWithoutAVersion_RunsAfterIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var race = await StartSelectorRaceAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        await race.RaceAsync(false);

        // Assert
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], race.Statuses);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_SelectorWriteBehindAnotherWithoutAVersion_SelectsItsValueInTheChangedList(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var race = await StartSelectorRaceAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        await race.RaceAsync(false);

        // Assert
        Assert.Equal(ScimPatchSelectorConcurrentWriteValues.BothCodes, race.RacedCodes);
        Assert.Equal((2, 2, true), race.RaceWrites);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_SelectorWriteBehindAnotherUnderTheSameVersion_FailsItsPrecondition(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var race = await StartSelectorRaceAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        await race.RaceAsync(true);

        // Assert
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.PreconditionFailed], race.Statuses);
        Assert.Equal(("412", (string?)null, SelectorRace.Precondition), SelectorRace.ErrorOf(race.ReplacementBody));

        Assert.Equal(ScimPatchSelectorConcurrentWriteValues.RemovedCodes, race.RacedCodes);
        Assert.Equal((1, 1, true), race.RaceWrites);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_RepeatedReplacementUnderTheRacedVersion_FailsItsPrecondition(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var race = await StartSelectorRaceAsync(databaseLevel, efLevel, cancellationToken);
        await race.RaceAsync(true);

        // Act
        var (status, body) = await race.RepeatReplacementAsync();

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, status);
        Assert.Equal(("412", (string?)null, SelectorRace.Precondition), SelectorRace.ErrorOf(body));
        Assert.Equal(race.RacedState, await race.ReadStateAsync());
    }
}
