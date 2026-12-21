namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimEntraUniquenessSpecification<TServer>
{
    private const string Import = "csv";

    [Theory]
    [DatabaseLines]
    public async Task ChangeAsync_EqualGroupNameInAnotherSource_AcceptsActivationOfTheOwnSource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        await host.CreateAsync("Groups", ScimEntraRuleHost.Group("Team"), Import, cancellationToken);
        await host.CreateAsync("Groups", ScimEntraRuleHost.Group("Team"), Source, cancellationToken);

        // Act
        var first = await host.ChangeAsync(ScimEntraRuleHost.Admin(Source), "entra", 0, true, cancellationToken);

        // Assert
        Assert.True(first.Accepted);
        Assert.Equal(1, first.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_EquivalentGroupNameInTheInactiveSource_IsStored(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        await CreateTeamInBothSourcesWithActiveSourceAsync(host, cancellationToken);

        // Act
        var (status, _) = await host.SubmitAsync(
            HttpMethod.Post,
            "Groups",
            ScimEntraRuleHost.Group("TEAM"),
            Import,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, status);
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_EquivalentGroupNameInTheActiveSource_IsRejectedWithTheGroupConflict(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        await CreateTeamInBothSourcesWithActiveSourceAsync(host, cancellationToken);

        // Act
        var result = await host.SubmitAsync(
            HttpMethod.Post,
            "Groups",
            ScimEntraRuleHost.Group("TEAM"),
            Source,
            cancellationToken);

        // Assert
        Assert.Equal(ScimEntraRuleHost.Conflict(ScimEntraRuleHost.GroupDetail), ScimEntraRuleHost.ErrorOf(result));
    }

    [Theory]
    [DatabaseLines]
    public async Task Get_FilterBoundToTheActiveProfile_FindsOnlyTheGroupOfTheOwnSource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        var own = await CreateTeamInBothSourcesWithActiveSourceAsync(host, cancellationToken);

        // Act
        var bound = await host.SendAsync(
            HttpMethod.Get,
            "Groups?startIndex=1&count=10&filter=" + Uri.EscapeDataString("displayName eq \"team\""),
            null,
            HttpStatusCode.OK,
            Source + "/entra",
            cancellationToken);

        // Assert
        Assert.Equal(
            own,
            Assert
                .Single(
                    bound
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task ChangeAsync_ConflictInOneSource_RefusesItAndKeepsItsResourcesAndTheProfileOfTheOtherSource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        var (one, two) = await CreateImportConflictBesideActiveSourceAsync(host, cancellationToken);
        var before = await VersionsAsync(host, [one, two], cancellationToken);

        // Act
        var refused = await host.ChangeAsync(ScimEntraRuleHost.Admin(Import), "entra", 0, true, cancellationToken);

        // Assert
        Assert.False(refused.Accepted);
        Assert.Equal(0, refused.Revision);
        Assert.Equal(
            GroupConflicts(one, two),
            refused
                .Conflicts
                .OrderBy(item => item.ResourceId, StringComparer.Ordinal)
                .ToArray());

        Assert.Equal((false, 0), await host.StateAsync(Import, "entra", cancellationToken));
        Assert.Equal((true, 1), await host.StateAsync(Source, "entra", cancellationToken));
        Assert.Equal(before, await VersionsAsync(host, [one, two], cancellationToken));
        Assert.Equal(2, await CountAsync(host, "Groups", Import, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_EquivalentGroupNameAfterRefusedActivation_IsStoredInTheRefusedSource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        await CreateImportConflictBesideActiveSourceAsync(host, cancellationToken);
        await host.ChangeAsync(ScimEntraRuleHost.Admin(Import), "entra", 0, true, cancellationToken);

        // Act
        var (status, _) = await host.SubmitAsync(
            HttpMethod.Post,
            "Groups",
            ScimEntraRuleHost.Group("team"),
            Import,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, status);
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_EquivalentGroupNameAfterRefusedActivationOfAnotherSource_IsRejectedInTheActiveSource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        await CreateImportConflictBesideActiveSourceAsync(host, cancellationToken);
        await host.ChangeAsync(ScimEntraRuleHost.Admin(Import), "entra", 0, true, cancellationToken);

        // Act
        var result = await host.SubmitAsync(
            HttpMethod.Post,
            "Groups",
            ScimEntraRuleHost.Group("team"),
            Source,
            cancellationToken);

        // Assert
        Assert.Equal(ScimEntraRuleHost.Conflict(ScimEntraRuleHost.GroupDetail), ScimEntraRuleHost.ErrorOf(result));
    }

    // WHY: A refused activation, the correction, the accepted activation and the deactivation form one sequence; the
    // contract is that the corrected source is activated after the first source and deactivated again without changing
    // its resources or the profile of the first source.
    [Theory]
    [DatabaseLines]
    public async Task ChangeAsync_CorrectedSourceActivatedAndDeactivated_KeepsItsResourcesAndTheOtherProfile(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        var admin = ScimEntraRuleHost.Admin(Import);
        var (one, two) = await CreateImportConflictBesideActiveSourceAsync(host, cancellationToken);

        // Act
        var refused = await host.ChangeAsync(admin, "entra", 0, true, cancellationToken);
        await RenameImportGroupAsync(host, two, "Crew", cancellationToken);
        var before = await VersionsAsync(host, [one, two], cancellationToken);
        var accepted = await host.ChangeAsync(admin, "entra", 0, true, cancellationToken);
        var removed = await host.ChangeAsync(admin, "entra", 1, false, cancellationToken);

        // Assert
        Assert.False(refused.Accepted);
        Assert.True(accepted.Accepted);
        Assert.Equal(1, accepted.Revision);
        Assert.True(removed.Accepted);
        Assert.Equal((false, 2), await host.StateAsync(Import, "entra", cancellationToken));
        Assert.Equal((true, 1), await host.StateAsync(Source, "entra", cancellationToken));
        Assert.Equal(before, await VersionsAsync(host, [one, two], cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_EquivalentGroupNameInTheCorrectedAndActivatedSource_IsRejectedWithTheGroupConflict(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        var (_, two) = await CreateImportConflictBesideActiveSourceAsync(host, cancellationToken);
        await RenameImportGroupAsync(host, two, "Crew", cancellationToken);
        await ActivateAsync(host, Import, cancellationToken);

        // Act
        var result = await host.SubmitAsync(
            HttpMethod.Post,
            "Groups",
            ScimEntraRuleHost.Group("CREW"),
            Import,
            cancellationToken);

        // Assert
        Assert.Equal(ScimEntraRuleHost.Conflict(ScimEntraRuleHost.GroupDetail), ScimEntraRuleHost.ErrorOf(result));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_EquivalentGroupNameAfterDeactivatingTheCorrectedSource_IsStoredThere(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        await ActivateAndDeactivateCorrectedImportAsync(host, cancellationToken);

        // Act
        var (status, _) = await host.SubmitAsync(
            HttpMethod.Post,
            "Groups",
            ScimEntraRuleHost.Group("CREW"),
            Import,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, status);
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_EquivalentGroupNameAfterDeactivatingTheCorrectedSource_IsStillRejectedInTheFirstSource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        await ActivateAndDeactivateCorrectedImportAsync(host, cancellationToken);
        await host.CreateAsync("Groups", ScimEntraRuleHost.Group("Crew"), Source, cancellationToken);

        // Act
        var result = await host.SubmitAsync(
            HttpMethod.Post,
            "Groups",
            ScimEntraRuleHost.Group("CREW"),
            Source,
            cancellationToken);

        // Assert
        Assert.Equal(ScimEntraRuleHost.Conflict(ScimEntraRuleHost.GroupDetail), ScimEntraRuleHost.ErrorOf(result));
    }

    /// <summary>Creates Team in both sources, activates the profile of the own source and returns its group.</summary>
    private static async Task<string> CreateTeamInBothSourcesWithActiveSourceAsync(
        ScimEntraRuleHost host,
        CancellationToken cancellationToken
    )
    {
        await host.CreateAsync("Groups", ScimEntraRuleHost.Group("Team"), Import, cancellationToken);
        var own = await host.CreateAsync("Groups", ScimEntraRuleHost.Group("Team"), Source, cancellationToken);
        await ActivateAsync(host, Source, cancellationToken);

        return own;
    }

    /// <summary>
    ///     Activates the profile of the own source on the group Team and creates the equivalent names Team and TEAM in
    ///     the import source.
    /// </summary>
    private static async Task<(string One, string Two)> CreateImportConflictBesideActiveSourceAsync(
        ScimEntraRuleHost host,
        CancellationToken cancellationToken
    )
    {
        await host.CreateAsync("Groups", ScimEntraRuleHost.Group("Team"), Source, cancellationToken);
        await ActivateAsync(host, Source, cancellationToken);
        var one = await host.CreateAsync("Groups", ScimEntraRuleHost.Group("Team"), Import, cancellationToken);
        var two = await host.CreateAsync("Groups", ScimEntraRuleHost.Group("TEAM"), Import, cancellationToken);

        return (one, two);
    }

    private static async Task ActivateAndDeactivateCorrectedImportAsync(
        ScimEntraRuleHost host,
        CancellationToken cancellationToken
    )
    {
        var (_, two) = await CreateImportConflictBesideActiveSourceAsync(host, cancellationToken);
        await RenameImportGroupAsync(host, two, "Crew", cancellationToken);
        await ActivateAsync(host, Import, cancellationToken);
        var removed = await host.ChangeAsync(ScimEntraRuleHost.Admin(Import), "entra", 1, false, cancellationToken);
        if (!removed.Accepted)
        {
            throw new InvalidOperationException("The arranged profile deactivation was refused.");
        }
    }

    private static async Task RenameImportGroupAsync(
        ScimEntraRuleHost host,
        string id,
        string name,
        CancellationToken cancellationToken
    ) => await host.SendAsync(
        HttpMethod.Put,
        "Groups/" + id,
        ScimEntraRuleHost.Group(name),
        HttpStatusCode.OK,
        Import,
        cancellationToken);

    private static async Task<string[]> VersionsAsync(
        ScimEntraRuleHost host,
        string[] groups,
        CancellationToken cancellationToken
    )
    {
        List<string> versions = [];
        foreach (var id in groups)
        {
            var group = await host.SendAsync(
                HttpMethod.Get,
                "Groups/" + id,
                null,
                HttpStatusCode.OK,
                Import,
                cancellationToken);

            versions.Add(
                group
                    .GetProperty("displayName")
                    .GetString()
                + " "
                + group
                    .GetProperty("meta")
                    .GetProperty("version")
                    .GetString());
        }

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        return versions.ToArray();
    }
}
