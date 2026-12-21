using Lab = Doka.EntityFrameworkCore.Scim.Specification.ScimEntraLab;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimEntraCompatibilitySpecification<TServer>
{
    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Get_RepairedGroupForAnEntraCaller_Returns200(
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
        var reply = await lab.SendAsync(HttpMethod.Get, "Groups/" + lab.IdOf("two"), actor: "entra");

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll, "?startIndex=1", "split")]
    [DatabaseLines(QueryTrackingBehavior.TrackAll, "Users?startIndex=1", "rebound")]
    [DatabaseLines(QueryTrackingBehavior.NoTracking, "?startIndex=1", "split")]
    [DatabaseLines(QueryTrackingBehavior.NoTracking, "Users?startIndex=1", "rebound")]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution, "?startIndex=1", "split")]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution, "Users?startIndex=1", "rebound")]
    public async Task Get_ListForACallerBoundToTwoConnections_Returns503WithoutResults(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking,
        string path,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeActivatedAsync();

        // Act
        var reply = await lab.SendAsync(HttpMethod.Get, path, actor: actor);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
        Assert.Equal(
            "503",
            reply
                .Body
                .GetProperty("status")
                .GetString());

        Assert.False(reply.Body.TryGetProperty("Resources", out _));
        Assert.False(reply.Body.TryGetProperty("totalResults", out _));
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Get_UserForACallerWhoseConnectionChangesBetweenResolutions_Returns404WithoutTheUser(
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
        var reply = await lab.SendAsync(HttpMethod.Get, "Users/" + lab.IdOf("user"), actor: "rebound-read");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, reply.Status);
        Assert.Equal(
            "404",
            reply
                .Body
                .GetProperty("status")
                .GetString());

        Assert.False(reply.Body.TryGetProperty("userName", out _));
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Get_ListForAnEntraCaller_ReturnsEveryResource(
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
        var reply = await lab.SendAsync(HttpMethod.Get, "?startIndex=1", actor: "entra");

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Equal(
            3,
            reply
                .Body
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Post_GroupNameEqualUnderEntraMatching_Returns409(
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
        var reply = await lab.SendAsync(HttpMethod.Post, "Groups", Lab.Group("STRASSE"));

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, reply.Status);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Put_GroupRenamedToANameEqualUnderEntraMatching_Returns409(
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
        var reply = await lab.SendAsync(HttpMethod.Put, "Groups/" + lab.IdOf("two"), Lab.Group("STRASSE"), "entra");

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, reply.Status);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Patch_SecondWorkEmailUnderTheActiveProfile_Returns400(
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
        var reply = await lab.SendAsync(
            HttpMethod.Patch,
            "Users/" + lab.IdOf("user"),
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
            "Operations":[{"op":"add","path":"emails","value":[{"type":"work","value":"third@example.org"}]}]}
            """);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Post_GroupNameEqualUnderEntraMatchingInAnotherSource_Returns201(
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
        var reply = await lab.SendAsync(HttpMethod.Post, "Groups", Lab.Group("STRASSE"), "foreign");

        // Assert
        Assert.Equal(HttpStatusCode.Created, reply.Status);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Get_DisplayNameSearchForAnEntraCaller_ReturnsOnlyTheGroupOfItsSource(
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
        await lab.ArrangeAsync(
            "foreign",
            HttpMethod.Post,
            "Groups",
            Lab.Group("STRASSE"),
            HttpStatusCode.Created,
            "foreign");

        var search = "Groups?startIndex=1&count=10&filter=" + Uri.EscapeDataString("displayName eq \"STRASSE\"");

        // Act
        var reply = await lab.SendAsync(HttpMethod.Get, search, actor: "entra");

        // Assert
        Assert.Equal(
            1,
            reply
                .Body
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(
            lab.IdOf("one"),
            reply
                .Body
                .GetProperty("Resources")[0]
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Writes_RejectedUnderTheActiveProfile_AddNeitherJournalNorEffect(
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
        // WHY: Both rejected writes must leave the stored history alone, so they run in order.
        await lab.SendAsync(HttpMethod.Put, "Groups/" + lab.IdOf("two"), Lab.Group("STRASSE"), "entra");
        await lab.SendAsync(HttpMethod.Post, "Users", Lab.User(true));

        // Assert
        Assert.Equal((2, 2), await lab.CountWritesAsync(lab.IdOf("two")));
        Assert.Equal((2, 2), await lab.CountWritesAsync(lab.IdOf("user")));
    }
}
