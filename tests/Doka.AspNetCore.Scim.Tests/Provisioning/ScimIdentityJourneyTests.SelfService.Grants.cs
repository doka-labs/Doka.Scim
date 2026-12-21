namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    [Fact]
    public async Task GetMe_DirectoryClientWithoutASubject_Returns404WithoutLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateSelfServiceUserAsync(cancellationToken);

        // Act
        using var noSubject = await SendAsync(HttpMethod.Get, "Me", "directory-client", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, noSubject.StatusCode);
        Assert.Null(noSubject.Headers.Location);
    }

    [Fact]
    public async Task PatchUser_DirectoryClientGrant_ReturnsOnlyTheDirectoryFields()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (item, _) = await CreateSelfServiceUserAsync(cancellationToken);

        // Act
        using var directory = await SendAsync(
            HttpMethod.Patch,
            item,
            "directory-client",
            DeactivatePatch,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, directory.StatusCode);
        using var directoryView = await ReadAsync(directory, cancellationToken);
        Assert.False(
            directoryView
                .RootElement
                .GetProperty("active")
                .GetBoolean());

        Assert.False(directoryView.RootElement.TryGetProperty("displayName", out _));
    }

    [Fact]
    public async Task PatchMe_OwnerWithoutTheActiveGrant_Returns403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateSelfServiceUserAsync(cancellationToken);

        // Act
        using var forbidden = await SendAsync(
            HttpMethod.Patch,
            "Me",
            "profile-owner",
            DeactivatePatch,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task PatchMe_OwnerRenameGrantRevokedDuringResolution_Returns403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateSelfServiceUserAsync(cancellationToken);
        var binding = App.Services.GetRequiredService<SubjectBinding>();
        binding.AfterResolve = () => binding.AfterResolve = () => binding.OwnerMayRename = false;

        // Act
        using var fieldRevoked = await SendAsync(
            HttpMethod.Patch,
            "Me",
            "profile-owner",
            RenameDisplayPatch,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, fieldRevoked.StatusCode);
    }

    [Fact]
    public async Task PatchMe_OwnerWithTheRenameGrant_RenamesAtTheUserLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, location) = await CreateSelfServiceUserAsync(cancellationToken);
        App.Services.GetRequiredService<SubjectBinding>()
            .OwnerMayRename = true;

        // Act
        using var owner = await SendAsync(
            HttpMethod.Patch,
            "Me",
            "profile-owner",
            RenameDisplayPatch,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, owner.StatusCode);
        Assert.Equal(location, owner.Headers.Location);
    }

    [Fact]
    public async Task GetMe_Delegate_ReturnsOnlyTheDelegatedFields()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateSelfServiceUserAsync(cancellationToken);
        App.Services.GetRequiredService<SubjectBinding>()
            .OwnerMayRename = true;

        using var owner = await SendAsync(
            HttpMethod.Patch,
            "Me",
            "profile-owner",
            RenameDisplayPatch,
            cancellationToken);

        // Act
        using var delegated = await SendAsync(HttpMethod.Get, "Me", "profile-delegate", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, delegated.StatusCode);
        using var delegatedView = await ReadAsync(delegated, cancellationToken);
        Assert.Equal(
            "Alice Updated",
            delegatedView
                .RootElement
                .GetProperty("displayName")
                .GetString());

        Assert.False(delegatedView.RootElement.TryGetProperty("active", out _));
    }

    [Fact]
    public async Task PatchUser_Delegate_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (item, _) = await CreateSelfServiceUserAsync(cancellationToken);

        // Act
        using var noMutation = await SendAsync(
            HttpMethod.Patch,
            item,
            "profile-delegate",
            RenameDisplayPatch,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, noMutation.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetSubject_DelegationRevoked_Returns404WithoutLocation(
        bool throughAlias
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (item, _) = await CreateSelfServiceUserAsync(cancellationToken);
        App.Services.GetRequiredService<SubjectBinding>()
            .DelegateAuthorized = false;

        // Act
        using var revoked = await SendAsync(
            HttpMethod.Get,
            throughAlias
                ? "Me"
                : item,
            "profile-delegate",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, revoked.StatusCode);
        Assert.Null(revoked.Headers.Location);
    }

    [Fact]
    public async Task GetMe_OwnerAfterTheDelegationIsRevoked_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateSelfServiceUserAsync(cancellationToken);
        App.Services.GetRequiredService<SubjectBinding>()
            .DelegateAuthorized = false;

        // Act
        using var stillOwner = await SendAsync(HttpMethod.Get, "Me", "profile-owner", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, stillOwner.StatusCode);
    }

    // WHY: The provisioning, self-service and delegation grants act on one user in this order; the contract is that the
    // journal records exactly the writes those grants committed, by the actor that made them.
    [Fact]
    public async Task ChangeUser_ThroughEveryGrant_JournalsOnlyTheCommittedWritesByTheirActors()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (item, _) = await CreateSelfServiceUserAsync(cancellationToken);
        var binding = App.Services.GetRequiredService<SubjectBinding>();

        // Act
        using var directory = await SendAsync(
            HttpMethod.Patch,
            item,
            "directory-client",
            DeactivatePatch,
            cancellationToken);

        using var forbidden = await SendAsync(
            HttpMethod.Patch,
            "Me",
            "profile-owner",
            DeactivatePatch,
            cancellationToken);

        binding.AfterResolve = () => binding.AfterResolve = () => binding.OwnerMayRename = false;
        using var fieldRevoked = await SendAsync(
            HttpMethod.Patch,
            "Me",
            "profile-owner",
            RenameDisplayPatch,
            cancellationToken);

        binding.AfterResolve = null;
        binding.OwnerMayRename = true;
        using var owner = await SendAsync(
            HttpMethod.Patch,
            "Me",
            "profile-owner",
            RenameDisplayPatch,
            cancellationToken);

        using var noMutation = await SendAsync(
            HttpMethod.Patch,
            item,
            "profile-delegate",
            RenameDisplayPatch,
            cancellationToken);

        // Assert
        await using var scope = App.Services.CreateAsyncScope();
        var actors = await scope
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Set<ScimJournalEntry>()
            .Where(row => row.ResourceId == binding.Id)
            .OrderBy(row => row.Revision)
            .Select(row => row.ActorId)
            .ToArrayAsync(cancellationToken);

        Assert.Equal(["source-a", "directory-client", "profile-owner"], actors);
    }

    private async Task<(string Item, Uri? Location)> CreateSelfServiceUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "source-a",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","displayName":"Alice",
            "active":true}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var body = await ReadAsync(created, cancellationToken);
        var binding = App.Services.GetRequiredService<SubjectBinding>();
        binding.Id = body
                .RootElement
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The arranged value is no string.");

        binding.DelegateAuthorized = true;

        return ("Users/" + binding.Id, created.Headers.Location);
    }
}
