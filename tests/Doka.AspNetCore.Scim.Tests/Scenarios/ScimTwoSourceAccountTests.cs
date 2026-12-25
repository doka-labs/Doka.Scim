using Doka.Scim.Protocol.Accounts;

namespace Doka.AspNetCore.Scim.Tests.Scenarios;

public sealed partial class ScimTwoSourceAccountTests
{
    private const string Base = "directory";
    private const string Csv = "finance";
    private const string FinanceTenant = "finance-tenant";
    private const string Target = "application";
    private static readonly string s_enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
    private static readonly ScimAccountIdentity s_account = new("employee-52", "incarnation-1");

    [Fact]
    public async Task PostUser_DirectoryClientCreatesTheBaseUser_Returns201()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.Started, cancellationToken);

        // Act
        var source = await journey.SendAsync(
            "directory-client",
            HttpMethod.Post,
            "Users",
            Journey.BaseUser,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, source.Status);
    }

    [Fact]
    public async Task PostUser_AccountOfAnotherUserOfTheTenant_Returns409UniquenessWithoutCreating()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.BaseLinked, cancellationToken);
        journey.ResolveEveryUser();

        // Act
        var refused = await journey.SendAsync(
            "directory-client",
            HttpMethod.Post,
            "Users",
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"second","externalId":"second"}""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, refused.Status);
        Assert.Equal(
            "uniqueness",
            refused
                .Body
                .GetProperty("scimType")
                .GetString());

        var found = await journey.FindAsync("directory-client", "second", cancellationToken);
        Assert.Equal(
            0,
            found
                .Body
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task RunAsync_CallerWithoutWriteGrants_ReportsTheRecordAsDenied()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.BaseCreated, cancellationToken);

        // Act
        var import = await journey.ImportAsync(Journey.CsvIntruder, cancellationToken);

        // Assert
        Assert.Equal(
            ScimSourceSyncOutcome.Denied,
            Assert.Single(import.Report.Results)
                .Outcome);
    }

    [Fact]
    public async Task RunAsync_AuthorizedFileChannel_CreatesAUserDistinctFromTheBaseUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.CsvDenied, cancellationToken);

        // Act
        var import = await journey.ImportAsync(Journey.CsvWriter, cancellationToken);

        // Assert
        Assert.Equal(
            ScimSourceSyncOutcome.Created,
            Assert.Single(import.Report.Results)
                .Outcome);

        Assert.NotNull(import.Id);
        Assert.NotEqual(journey.BaseId, import.Id);
    }

    [Fact]
    public async Task RunAsync_SameFileAgain_ReportsUnchangedWithoutTouchingTheLocalAccount()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.CsvApplied, cancellationToken);

        // Act
        var import = await journey.ImportAsync(Journey.CsvWriter, cancellationToken);
        var local = await journey.LocalAsync(cancellationToken);

        // Assert
        Assert.Equal(
            ScimSourceSyncOutcome.Unchanged,
            Assert.Single(import.Report.Results)
                .Outcome);

        Assert.Equal(journey.CsvId, import.Id);
        Assert.Null(local.Name);
        Assert.Null(local.Cost);
    }

    [Fact]
    public async Task LinkAsync_CsvUserNotApprovedByTheHost_ThrowsUnauthorizedAccess()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.CsvReplayed, cancellationToken);

        // Act
        var refused = await journey.LinkWithoutApprovalAsync(cancellationToken);

        // Assert
        Assert.IsType<UnauthorizedAccessException>(refused);
    }

    [Fact]
    public async Task LinkAsync_BaseUserApprovedByTheHost_ProjectsTheDirectoryNameWithoutACost()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.LinkRefused, cancellationToken);
        journey.Approve(Base);

        // Act
        await journey.LinkAsync(Base, cancellationToken);
        var initial = await journey.LocalAsync(cancellationToken);

        // Assert
        Assert.Equal("Directory Name", initial.Name);
        Assert.Null(initial.Cost);
    }

    [Fact]
    public async Task PostGroup_LinkedBaseUserJoinsTheDirectoryGroup_Returns201AndGrantsTheReaderRight()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.CsvLinked, cancellationToken);

        // Act
        var created = await journey.PostMembershipAsync("directory-client", journey.BaseId, cancellationToken);
        var rights = await journey.RightsAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.Status);
        Assert.Equal(["reader"], rights);
    }

    [Fact]
    public async Task PostGroup_LinkedCsvUserJoinsTheFinanceGroup_Returns201AndCombinesBothSourcesInTheAccount()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.BaseMember, cancellationToken);

        // Act
        var created = await journey.PostMembershipAsync("finance-client", journey.CsvId, cancellationToken);
        var rights = await journey.RightsAsync(cancellationToken);
        var combined = await journey.LocalAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.Status);
        Assert.Equal(["finance-reader", "reader"], rights);
        Assert.Equal(
            ("Host Override", "Private-Cost-52", true, false),
            (combined.Name, combined.Cost, combined.LocalRight, combined.Effective));
    }

    [Fact]
    public async Task InspectAsync_CsvLinkWithoutASourceActiveValue_ReportsTheAccountAsDesiredActive()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.CsvMember, cancellationToken);

        // Act
        var csvLink = await journey.Admin.InspectAsync(Journey.CsvScope, Target, journey.CsvId, cancellationToken);

        // Assert
        Assert.NotNull(csvLink);
        Assert.Equal(s_account, csvLink.Account);
        Assert.True(csvLink.DesiredActive);
        Assert.Null(csvLink.SourceActive);
    }

    [Fact]
    public async Task InspectAsync_BaseLinkAfterTheCsvLink_StillReportsTheSameAccount()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.CsvMember, cancellationToken);

        // Act
        var baseLink = await journey.Admin.InspectAsync(Journey.BaseScope, Target, journey.BaseId, cancellationToken);

        // Assert
        Assert.NotNull(baseLink);
        Assert.Equal(s_account, baseLink.Account);
    }

    [Fact]
    public async Task PatchUser_CsvSourceDeactivatesItsUser_Returns200AndPausesTheCsvContributions()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.CsvMember, cancellationToken);

        // Act
        var patched = await journey.SendAsync(
            "finance-client",
            HttpMethod.Patch,
            "Users/" + journey.CsvId,
            Journey.CsvPatch,
            cancellationToken);

        var rights = await journey.RightsAsync(cancellationToken);
        var paused = await journey.Admin.InspectAsync(Journey.CsvScope, Target, journey.CsvId, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patched.Status);
        Assert.Equal(["reader"], rights);
        Assert.NotNull(paused);
        Assert.True(paused.ContributionsPaused);
        Assert.True(paused.DesiredActive);
    }

    [Fact]
    public async Task SetProfileOverrideAsync_NameOverrideCleared_RestoresTheDirectoryNameAndKeepsTheCsvCost()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.CsvPaused, cancellationToken);

        // Act
        await journey.ClearNameOverrideAsync(cancellationToken);
        var combined = await journey.LocalAsync(cancellationToken);

        // Assert
        Assert.Equal(
            ("Directory Name", "Private-Cost-52", true, false, true),
            (combined.Name, combined.Cost, combined.LocalRight, combined.Effective, combined.SecurityLocked));
    }
}
