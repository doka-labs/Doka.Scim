using Lab = Doka.EntityFrameworkCore.Scim.Specification.ScimEntraLab;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimEntraCompatibilitySpecification<TServer>
{
    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ChangeAsync_DeactivatingTheEntraBinding_IsAccepted(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeActivatedAsync();

        // Act
        var change = await lab.ChangeAsync(Lab.Admin, "entra", 2, false);

        // Assert
        Assert.True(change.Accepted);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Get_GroupForAnEntraCallerWhoseBindingIsInactive_Returns503(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeEntraDeactivatedAsync();

        // Act
        var reply = await lab.SendAsync(HttpMethod.Get, "Groups/" + lab.IdOf("two"), actor: "entra");

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Post_GroupNameEqualUnderEntraMatchingWhileAnotherBindingIsActive_Returns409(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeEntraDeactivatedAsync();

        // Act
        var reply = await lab.SendAsync(HttpMethod.Post, "Groups", Lab.Group("STRASSE"));

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, reply.Status);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Post_ConcurrentGroupNamesThatDifferOnlyInCase_CreateOneAndConflictOnce(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeEntraDeactivatedAsync();

        // Act
        var replies = await Task.WhenAll(
            lab.SendAsync(HttpMethod.Post, "Groups", Lab.Group("parallel")),
            lab.SendAsync(HttpMethod.Post, "Groups", Lab.Group("PARALLEL")));

        // Assert
        Assert.Equal(
            [HttpStatusCode.Created, HttpStatusCode.Conflict],
            replies
                .Select(reply => reply.Status)
                .Order()
                .ToArray());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Post_GroupNameEqualUnderEntraMatchingWithoutAnActiveBinding_Returns201(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeAllDeactivatedAsync();

        // Act
        var reply = await lab.SendAsync(HttpMethod.Post, "Groups", Lab.Group("STRASSE"));

        // Assert
        Assert.Equal(HttpStatusCode.Created, reply.Status);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ChangeAsync_ActivationWhileADuplicateGroupExists_IsRejected(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeDuplicateAsync();

        // Act
        var change = await lab.ChangeAsync(Lab.Admin, "entra", 4, true);

        // Assert
        Assert.False(change.Accepted);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ChangeAsync_ActivationAfterTheDuplicateIsDeleted_IsAccepted(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeDuplicateAsync();
        await lab.ArrangeAsync(
            "deleted",
            HttpMethod.Delete,
            "Groups/" + lab.IdOf("final"),
            null,
            HttpStatusCode.NoContent);

        // Act
        var change = await lab.ChangeAsync(Lab.Admin, "entra", 4, true);

        // Assert
        Assert.True(change.Accepted);
    }
}
