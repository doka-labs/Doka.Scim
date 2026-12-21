namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimCustomCredentialTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchAsync_ImmutableOwnerAddedAndItsChildRepeatedInAnotherCase_StoresOneNewRevision(
        bool multiValued
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DepotJourney.ArrangeAsync(multiValued, DepotStep.AddBadge, cancellationToken);

        // Act
        var first = await journey.AddBadgeAsync(cancellationToken);

        // Assert
        Assert.Equal(journey.Created.Revision + 1, first.Revision);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchAsync_WriteOnlyChildRepeatedInOtherCases_KeepsTheRevisionWithoutReturningTheChild(
        bool multiValued
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DepotJourney.ArrangeAsync(
            multiValued,
            DepotStep.RepeatChild,
            cancellationToken);

        // Act
        var equivalent = await journey.RepeatChildAsync(cancellationToken);

        // Assert
        Assert.Equal(journey.First.Revision, equivalent.Revision);
        Assert.DoesNotContain("fixture-code", equivalent.Resource.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchAsync_WholeImmutableOwnerRepeatedInAnotherCase_KeepsTheRevision(
        bool multiValued
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DepotJourney.ArrangeAsync(
            multiValued,
            DepotStep.RepeatWholeBadge,
            cancellationToken);

        // Act
        var whole = await journey.RepeatWholeBadgeAsync(cancellationToken);

        // Assert
        Assert.Equal(journey.First.Revision, whole.Revision);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchAsync_WholeImmutableOwnerChangedAndRestoredInOneRequest_ThrowsMutabilityError(
        bool multiValued
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DepotJourney.ArrangeAsync(
            multiValued,
            DepotStep.ChangeWholeBadge,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.ChangeWholeBadgeAsync(cancellationToken));

        // Assert
        var fullChange = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", fullChange.ScimType);
    }

    [Fact]
    public async Task PatchAsync_SelectedImmutableOwnerGivenAnotherChildValue_ThrowsMutabilityError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DepotJourney.ArrangeAsync(
            true,
            DepotStep.ChangeSelectedBadge,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.ChangeSelectedBadgeAsync(cancellationToken));

        // Assert
        var selected = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", selected.ScimType);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchAsync_WriteOnlyChildChangedAndRestoredAfterAnOrdinaryEdit_ThrowsMutabilityAndRollsBack(
        bool multiValued
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DepotJourney.ArrangeAsync(
            multiValued,
            DepotStep.ChangeChildAfterNote,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.ChangeChildAfterNoteAsync(cancellationToken));
        var envelope = await journey.EnvelopeAsync(cancellationToken);
        var after = await journey.GetAsync(journey.Id, cancellationToken);
        var journal = await journey.JournalCountAsync(cancellationToken);

        // Assert
        var changed = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", changed.ScimType);
        Assert.Equal(journey.InitialEnvelope, envelope);
        Assert.NotNull(after);
        Assert.Equal(journey.First.Revision, after.Revision);
        Assert.Equal(
            "before",
            after
                .Resource
                .GetProperty("note")
                .GetString());

        Assert.Equal(2, journal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchAsync_ChildOfAnOwnerAddedInTheSameRequestOverridden_ThrowsMutabilityAndSealsNothing(
        bool multiValued
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DepotJourney.ArrangeAsync(
            multiValued,
            DepotStep.OverrideAddedBadge,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.OverrideAddedBadgeAsync(cancellationToken));
        var sealedRows = await journey.PrivateRowCountAsync(cancellationToken);

        // Assert
        var overridden = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", overridden.ScimType);
        Assert.Equal(1, sealedRows);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchAsync_ChildAssignedToAnOwnerAddedWithoutItInTheSameRequest_ThrowsMutabilityAndAddsNoOwner(
        bool multiValued
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DepotJourney.ArrangeAsync(
            multiValued,
            DepotStep.AssignChildLate,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.AssignChildLateAsync(cancellationToken));
        var untouched = await journey.GetAsync(journey.SecondId, cancellationToken);

        // Assert
        var late = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", late.ScimType);
        Assert.NotNull(untouched);
        Assert.False(untouched.Resource.TryGetProperty("badge", out _));
    }

    [Fact]
    public async Task PatchAsync_ChildOfTheSecondOwnerRepeatedInAnotherCase_KeepsTheRevision()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DepotJourney.ArrangeAsync(true, DepotStep.RepeatSecondOwner, cancellationToken);

        // Act
        var matching = await journey.RepeatSecondOwnerAsync(cancellationToken);

        // Assert
        Assert.Equal(journey.Pair.Revision, matching.Revision);
    }

    [Fact]
    public async Task PatchAsync_ChildOfTheSecondOwnerGivenTheValueOfTheFirst_ThrowsMutabilityError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DepotJourney.ArrangeAsync(true, DepotStep.ExchangeOwners, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.ExchangeOwnersAsync(cancellationToken));

        // Assert
        var exchanged = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", exchanged.ScimType);
    }

    private enum DepotStep
    {
        AddBadge,
        RepeatChild,
        RepeatWholeBadge,
        ChangeWholeBadge,
        ChangeSelectedBadge,
        ChangeChildAfterNote,
        OverrideAddedBadge,
        AssignChildLate,
        RepeatSecondOwner,
        ExchangeOwners,
    }
}
