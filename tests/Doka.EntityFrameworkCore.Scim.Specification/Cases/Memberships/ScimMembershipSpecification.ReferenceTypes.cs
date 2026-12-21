namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_NestedTeamOutsideTheReferenceTypes_Returns400InvalidValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        var child = await lab.Store.CreateGroupAsync(
            ScimMembershipValues.MemberTypeLab.Limited,
            new ScimGroupCreate("child"),
            TestCancellationToken);

        // Act
        var error = await lab.TryCreateParentAsync(
            ScimMembershipValues.MemberTypeLab.Limited,
            ScimMembershipValues.MemberTypeLab.Team,
            child.Id);

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "invalidValue"), (rejected.Status, rejected.ScimType));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_NestedTeamOutsideTheReferenceTypes_StoresNoEdgeAndJournalsOnlyTheChild(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        var child = await lab.Store.CreateGroupAsync(
            ScimMembershipValues.MemberTypeLab.Limited,
            new ScimGroupCreate("child"),
            TestCancellationToken);

        // Act
        await lab.TryCreateParentAsync(
            ScimMembershipValues.MemberTypeLab.Limited,
            ScimMembershipValues.MemberTypeLab.Team,
            child.Id);

        // Assert
        var counts = (await lab.CountAsync<ScimGroupMemberRecord>(), await lab.CountAsync<ScimGroupAffiliationRecord>(),
            await lab.CountAsync<ScimJournalEntry>());

        Assert.Equal((0, 0, 1), counts);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_GroupOutsideTheReferenceTypes_Returns400InvalidValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        var subject = await lab.Store.CreateUserAsync(
            ScimMembershipValues.MemberTypeLab.Limited,
            new ScimUserCreate("subject"),
            TestCancellationToken);

        // Act
        var error = await lab.TryCreateParentAsync(
            ScimMembershipValues.MemberTypeLab.Limited,
            ScimMembershipValues.Group,
            subject.Id);

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "invalidValue"), (rejected.Status, rejected.ScimType));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_GroupOutsideTheReferenceTypes_StoresNoEdgeAndJournalsOnlyTheSubject(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        var subject = await lab.Store.CreateUserAsync(
            ScimMembershipValues.MemberTypeLab.Limited,
            new ScimUserCreate("subject"),
            TestCancellationToken);

        // Act
        await lab.TryCreateParentAsync(
            ScimMembershipValues.MemberTypeLab.Limited,
            ScimMembershipValues.Group,
            subject.Id);

        // Assert
        var counts = (await lab.CountAsync<ScimGroupMemberRecord>(), await lab.CountAsync<ScimGroupAffiliationRecord>(),
            await lab.CountAsync<ScimJournalEntry>());

        Assert.Equal((0, 0, 1), counts);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_NestedGroupWithoutAReferenceRestriction_StoresTheEdgeAndTheAffiliation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        var eligible = await lab.Store.CreateGroupAsync(
            ScimMembershipValues.MemberTypeLab.Enabled,
            new ScimGroupCreate("eligible"),
            TestCancellationToken);

        // Act
        await lab.CreateParentAsync(
            ScimMembershipValues.MemberTypeLab.Enabled,
            ScimMembershipValues.Group,
            eligible.Id);

        // Assert
        var counts = (await lab.CountAsync<ScimGroupMemberRecord>(),
            await lab.CountAsync<ScimGroupAffiliationRecord>());

        Assert.Equal((1, 1), counts);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task GetAsync_IdOfTheTypeOfTheOtherCase_ReturnsNull(
        int databaseLevel,
        int efLevel,
        bool lowerType
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        await lab.ArrangeCaseTypesAsync();
        var (type, id) = new Dictionary<bool, (ScimResourceTypeDefinition, string)>
        {
            [false] = (ScimMembershipValues.MemberTypeLab.Upper, lab.LowerId),
            [true] = (ScimMembershipValues.MemberTypeLab.Lower, lab.UpperId),
        }[lowerType];

        // Act
        var read = await lab.Store.GetAsync(lab.CurrentScope, type, id, TestCancellationToken);

        // Assert
        Assert.Null(read);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_IdOfTheTypeOfTheOtherCase_Returns404(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        await lab.ArrangeCaseTypesAsync();
        var replacement = MemberTypeLab.UserInput(ScimMembershipValues.MemberTypeLab.Upper, "replacement");

        // Act
        var error = await Record.ExceptionAsync(() => lab.Store.ReplaceAsync(
            lab.CurrentScope,
            ScimMembershipValues.MemberTypeLab.Upper,
            lab.LowerId,
            replacement,
            null,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            404,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_IdOfTheTypeOfTheOtherCase_Returns404(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        await lab.ArrangeCaseTypesAsync();

        // Act
        var error = await Record.ExceptionAsync(() => lab.Store.DeleteAsync(
            lab.CurrentScope,
            ScimMembershipValues.MemberTypeLab.Lower,
            lab.UpperId,
            null,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            404,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_TypeOfTheOtherCaseRestrictedToNoIds_ReturnsOnlyTheUnrestrictedUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        await lab.ArrangeCaseTypesAsync();
        var upper = lab.BadgeRequest(ScimMembershipValues.MemberTypeLab.Upper);
        var lower = lab.BadgeRequest(ScimMembershipValues.MemberTypeLab.Lower) with { AllowedIds = [] };

        // Act
        var page = await lab.Search.SearchAsync([upper, lower], TestCancellationToken);

        // Assert
        Assert.Equal(1, page.TotalResults);
        Assert.Equal(
            lab.UpperId,
            Assert.Single(page.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_BothTypesThatDifferOnlyInCase_ReturnsBothUsers(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        await lab.ArrangeCaseTypesAsync();
        var upper = lab.BadgeRequest(ScimMembershipValues.MemberTypeLab.Upper);
        var lower = lab.BadgeRequest(ScimMembershipValues.MemberTypeLab.Lower);

        // Act
        var page = await lab.Search.SearchAsync([upper, lower], TestCancellationToken);

        // Assert
        Assert.Equal(2, page.TotalResults);
        Assert.Equal(
            new[] { lab.UpperId, lab.LowerId }
                .Order(StringComparer.Ordinal)
                .ToArray(),
            page
                .Resources
                .Select(row => row.Id)
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Theory]
    [DatabaseLines("badge", false)]
    [DatabaseLines("badge", true)]
    [DatabaseLines("BADGE", false)]
    [DatabaseLines("BADGE", true)]
    public async Task CreateAsync_MemberTypeNamingTheTypeOfTheOtherCase_Returns400InvalidValue(
        int databaseLevel,
        int efLevel,
        string spelling,
        bool withReference
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        await lab.ArrangeCaseTypesAsync();
        var reference = new Dictionary<bool, string?>
        {
            [false] = null,
            [true] = "StaffBadges/" + lab.UpperId,
        }[withReference];

        // Act
        var error = await lab.TryMakeGroupAsync(lab.UpperId, spelling, reference);

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "invalidValue"), (rejected.Status, rejected.ScimType));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_MemberTypeEqualityInCaseInsensitiveGroups_MatchesBothBadgeTypes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        await lab.ArrangeCaseTypesAsync();
        await lab.MakeGroupAsync(
            lab.UpperId,
            ScimMembershipValues.MemberTypeLab.Upper.Name,
            "StaffBadges/" + lab.UpperId);

        await lab.MakeGroupAsync(
            lab.LowerId,
            ScimMembershipValues.MemberTypeLab.Lower.Name,
            "GuestBadges/" + lab.LowerId);

        // Act
        var page = await lab.QueryAsync("members.type eq \"BADGE\"");

        // Assert
        Assert.Equal(2, page.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_CaseExactMemberTypeInAnotherCase_Returns400InvalidValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        lab.UseStrictness(true);
        var id = await lab.MakeUserAsync(ScimMembershipValues.MemberTypeLab.Upper, "staff");

        // Act
        var error = await lab.TryMakeGroupAsync(id, "BADGE", "StaffBadges/" + id);

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "invalidValue"), (rejected.Status, rejected.ScimType));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_CaseInsensitiveMemberTypeInAnotherCase_StoresTheGroup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        lab.UseStrictness(false);
        var id = await lab.MakeUserAsync(ScimMembershipValues.MemberTypeLab.Upper, "staff");

        // Act
        var error = await lab.TryMakeGroupAsync(id, "BADGE", "StaffBadges/" + id);

        // Assert
        Assert.Null(error);
    }
}
