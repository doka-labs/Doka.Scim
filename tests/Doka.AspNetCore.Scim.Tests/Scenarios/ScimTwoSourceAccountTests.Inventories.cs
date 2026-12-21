namespace Doka.AspNetCore.Scim.Tests.Scenarios;

public sealed partial class ScimTwoSourceAccountTests
{
    [Fact]
    public async Task GetUser_FinanceClientReadsTheImportedUser_ReturnsOnlyTheImportedFields()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.CsvReplayed, cancellationToken);

        // Act
        var csvView = await journey.GetAsync("finance-client", "Users/" + journey.CsvId, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, csvView.Status);
        Assert.Equal(
            "Private-Cost-52",
            csvView
                .Body
                .GetProperty(s_enterprise)
                .GetProperty("costCenter")
                .GetString());

        Assert.False(csvView.Body.TryGetProperty("displayName", out _));
        Assert.False(csvView.Body.TryGetProperty("active", out _));
    }

    [Theory]
    [InlineData("directory-client")]
    [InlineData("finance-client")]
    public async Task GetUser_ClientReadsTheUserOfTheOtherSource_Returns404(
        string principal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.CsvReplayed, cancellationToken);

        // Act
        var foreign = await journey.GetAsync(principal, "Users/" + journey.ForeignId(principal), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, foreign.Status);
    }

    [Fact]
    public async Task GetUser_DirectoryClientReadsTheBaseUserAfterTheCsvChanges_ReturnsOnlyTheDirectoryData()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.OverrideCleared, cancellationToken);

        // Act
        var baseAfter = await journey.GetAsync("directory-client", "Users/" + journey.BaseId, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, baseAfter.Status);
        Assert.Equal(
            "Directory Name",
            baseAfter
                .Body
                .GetProperty("displayName")
                .GetString());

        Assert.True(
            baseAfter
                .Body
                .GetProperty("active")
                .GetBoolean());

        Assert.DoesNotContain("Private-Cost-52", baseAfter.Body.GetRawText(), StringComparison.Ordinal);
        Assert.False(baseAfter.Body.TryGetProperty(s_enterprise, out _));
        Assert.Equal(
            "directory-17",
            baseAfter
                .Body
                .GetProperty("externalId")
                .GetString());
    }

    [Fact]
    public async Task GetUser_FinanceClientReadsItsUserAfterTheCsvChanges_ReturnsOnlyTheFinanceData()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.OverrideCleared, cancellationToken);

        // Act
        var csvView = await journey.GetAsync("finance-client", "Users/" + journey.CsvId, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, csvView.Status);
        Assert.Equal(
            "Finance Name",
            csvView
                .Body
                .GetProperty("displayName")
                .GetString());

        Assert.False(
            csvView
                .Body
                .GetProperty("active")
                .GetBoolean());

        Assert.Equal(
            "Private-Cost-52",
            csvView
                .Body
                .GetProperty(s_enterprise)
                .GetProperty("costCenter")
                .GetString());

        Assert.Equal(
            "52",
            csvView
                .Body
                .GetProperty("externalId")
                .GetString());
    }

    [Theory]
    [InlineData("directory-client", "directory-17")]
    [InlineData("finance-client", "52")]
    public async Task GetUsers_FilterOnTheExternalIdOfTheOwnSource_ReturnsExactlyTheOwnUser(
        string principal,
        string own
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.OverrideCleared, cancellationToken);

        // Act
        var found = await journey.FindAsync(principal, own, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, found.Status);
        Assert.Equal(
            1,
            found
                .Body
                .GetProperty("totalResults")
                .GetInt32());

        var hit = Assert.Single(
            found
                .Body
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            journey.OwnId(principal),
            hit
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            own,
            hit
                .GetProperty("externalId")
                .GetString());
    }

    [Theory]
    [InlineData("directory-client", "52")]
    [InlineData("finance-client", "directory-17")]
    public async Task GetUsers_FilterOnTheExternalIdOfTheOtherSource_ReturnsNoUser(
        string principal,
        string other
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.OverrideCleared, cancellationToken);

        // Act
        var absent = await journey.FindAsync(principal, other, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, absent.Status);
        Assert.Equal(
            0,
            absent
                .Body
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Empty(
            absent
                .Body
                .GetProperty("Resources")
                .EnumerateArray());
    }

    [Fact]
    public async Task PatchUser_FinanceUserAdoptsTheExternalIdOfTheBaseUser_Returns200WithoutMergingTheAccounts()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.OverrideCleared, cancellationToken);

        // Act
        var patched = await journey.SendAsync(
            "finance-client",
            HttpMethod.Patch,
            "Users/" + journey.CsvId,
            Journey.ExternalIdPatch,
            cancellationToken);

        var former = await journey.FindAsync("finance-client", "52", cancellationToken);
        var accounts = await journey.Db.Accounts.CountAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patched.Status);
        Assert.Equal(HttpStatusCode.OK, former.Status);
        Assert.Equal(
            0,
            former
                .Body
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(1, accounts);
    }

    [Theory]
    [InlineData("directory-client")]
    [InlineData("finance-client")]
    public async Task GetUsers_BothSourcesUseTheSameExternalId_ReturnsOnlyTheUserOfTheCallersSource(
        string principal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.ExternalIdAdopted, cancellationToken);

        // Act
        var page = await journey.FindAsync(principal, "directory-17", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Equal(
            1,
            page
                .Body
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(
            journey.OwnId(principal),
            Assert
                .Single(
                    page
                        .Body
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("id")
                .GetString());
    }
}
