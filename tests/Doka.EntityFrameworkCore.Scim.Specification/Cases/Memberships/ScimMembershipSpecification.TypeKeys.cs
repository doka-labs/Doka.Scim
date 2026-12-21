namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipSpecification<TServer>
{
    [Theory]
    [DatabaseLines("members.type eq \"Badge\"", true)]
    [DatabaseLines("members[type eq \"badge\"]", false)]
    [DatabaseLines("members.type sw \"B\"", true)]
    [DatabaseLines("not (members.type co \"Bad\")", false)]
    public async Task SearchAsync_ExactMemberTypeFilter_MatchesOnlyTheGroupOfThatCase(
        int databaseLevel,
        int efLevel,
        string filter,
        bool staff
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        await lab.ArrangeTypeKeysAsync();
        var expected = new Dictionary<bool, string>
        {
            [false] = lab.GuestGroup,
            [true] = lab.StaffGroup,
        }[staff];

        // Act
        var page = await lab.QueryAsync(filter);

        // Assert
        Assert.Equal(
            expected,
            Assert.Single(page.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_MemberTypeLessThanTheHigherKey_ReturnsTheLowerGroup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        await lab.ArrangeTypeKeysAsync();
        var ordered = new[] { ("Badge", lab.StaffGroup), ("badge", lab.GuestGroup) }
            .OrderBy(pair => pair.Item1, Comparer<string>.Create(ScimStringComparison.CompareKeys))
            .ToArray();

        // Act
        var page = await lab.QueryAsync("members.type lt " + JsonSerializer.Serialize(ordered[1].Item1));

        // Assert
        Assert.Equal(
            ordered[0].Item2,
            Assert.Single(page.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_MemberTypeGreaterThanTheLowerKey_ReturnsTheHigherGroup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        await lab.ArrangeTypeKeysAsync();
        var ordered = new[] { ("Badge", lab.StaffGroup), ("badge", lab.GuestGroup) }
            .OrderBy(pair => pair.Item1, Comparer<string>.Create(ScimStringComparison.CompareKeys))
            .ToArray();

        // Act
        var page = await lab.QueryAsync("members.type gt " + JsonSerializer.Serialize(ordered[0].Item1));

        // Assert
        Assert.Equal(
            ordered[1].Item2,
            Assert.Single(page.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_MemberTypeEqualToNull_ReturnsNoGroup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        await lab.ArrangeTypeKeysAsync();

        // Act
        var page = await lab.QueryAsync("members.type eq null");

        // Assert
        Assert.Empty(page.Resources);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortedByMemberTypeFirstPage_ReturnsTheLowerGroupAndANextPosition(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        await lab.ArrangeTypeKeysAsync();
        var ordered = new[] { ("Badge", lab.StaffGroup), ("badge", lab.GuestGroup) }
            .OrderBy(pair => pair.Item1, Comparer<string>.Create(ScimStringComparison.CompareKeys))
            .ToArray();

        // Act
        var page = await lab.QueryAsync(null, "members.type", count: 1);

        // Assert
        Assert.Equal(2, page.TotalResults);
        Assert.Equal(
            ordered[0].Item2,
            Assert.Single(page.Resources)
                .Id);

        Assert.NotNull(page.Next);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortedByMemberTypeSecondPage_ReturnsTheHigherGroup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await MemberTypeLab.StartAsync(database);
        await lab.ArrangeTypeKeysAsync();
        var ordered = new[] { ("Badge", lab.StaffGroup), ("badge", lab.GuestGroup) }
            .OrderBy(pair => pair.Item1, Comparer<string>.Create(ScimStringComparison.CompareKeys))
            .ToArray();

        var first = await lab.QueryAsync(null, "members.type", count: 1);

        // Act
        var page = await lab.QueryAsync(null, "members.type", count: 1, after: first.Next);

        // Assert
        Assert.Equal(
            ordered[1].Item2,
            Assert.Single(page.Resources)
                .Id);
    }
}
