namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Cursor pages read over HTTP by GET and by POST, forward and backward, while a concurrent write renames a group
/// that the page counted.
/// </summary>
public abstract partial class ScimLiveCursorSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimLiveCursorSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task Page_RenameAfterTheCount_ReturnsTheCountedTotal(
        int databaseLevel,
        int efLevel,
        bool post,
        bool backward
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CursorLab.StartAsync(database, post, backward, cancellationToken);

        // Act
        var page = await lab.PageDuringTheRenameAsync(backward);

        // Assert
        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Equal(
            6,
            page
                .Body
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task Page_RenameAfterTheCount_ReturnsTheGroupAndItsMemberInDisplayOrder(
        int databaseLevel,
        int efLevel,
        bool post,
        bool backward
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CursorLab.StartAsync(database, post, backward, cancellationToken);

        // Act
        var page = await lab.PageDuringTheRenameAsync(backward);

        // Assert
        Assert.Equal(
            [lab.GroupId, lab.MemberId],
            page
                .Body
                .GetProperty("Resources")
                .EnumerateArray()
                .Select(row => row
                    .GetProperty("id")
                    .GetString())
                .ToArray());
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task Page_RenameAfterTheCount_ReturnsTheDisplaysBeforeTheRename(
        int databaseLevel,
        int efLevel,
        bool post,
        bool backward
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CursorLab.StartAsync(database, post, backward, cancellationToken);

        // Act
        var page = await lab.PageDuringTheRenameAsync(backward);

        // Assert
        var rows = page.Body.GetProperty("Resources");
        Assert.Equal(
            "Alpha",
            rows[0]
                .GetProperty("displayName")
                .GetString());

        Assert.Equal(
            "Alpha",
            rows[1]
                .GetProperty("groups")[0]
                .GetProperty("display")
                .GetString());
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task Page_RenameAfterTheCount_ReturnsTheMemberInItsOriginalVersionWithoutTheNickName(
        int databaseLevel,
        int efLevel,
        bool post,
        bool backward
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CursorLab.StartAsync(database, post, backward, cancellationToken);

        // Act
        var page = await lab.PageDuringTheRenameAsync(backward);

        // Assert
        var member = page
            .Body
            .GetProperty("Resources")[1];

        Assert.Equal(CursorLab.Version(lab.Original), CursorLab.Version(member));
        Assert.False(member.TryGetProperty("nickName", out _));
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task Page_RenameAfterTheCount_StartedTheRenameTransactionDuringTheRead(
        int databaseLevel,
        int efLevel,
        bool post,
        bool backward
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CursorLab.StartAsync(database, post, backward, cancellationToken);

        // Act
        _ = await lab.PageDuringTheRenameAsync(backward);

        // Assert
        Assert.True(lab.Host.Started.Started.Task.IsCompletedSuccessfully);
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task Get_MemberAfterTheRename_ShowsTheNewDisplayInANewVersion(
        int databaseLevel,
        int efLevel,
        bool post,
        bool backward
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CursorLab.StartAsync(database, post, backward, cancellationToken);
        await lab.PageDuringTheRenameAsync(backward);

        // Act
        var fresh = await lab.Host.CallAsync(HttpMethod.Get, "Users/" + lab.MemberId);

        // Assert
        Assert.Equal(
            "Zulu",
            fresh
                .Body
                .GetProperty("groups")[0]
                .GetProperty("display")
                .GetString());

        Assert.NotEqual(CursorLab.Version(lab.Original), CursorLab.Version(fresh.Body));
        Assert.False(fresh.Body.TryGetProperty("nickName", out _));
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task Page_FirstPageAfterTheRename_CountsOnlyTheUsers(
        int databaseLevel,
        int efLevel,
        bool post,
        bool backward
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CursorLab.StartAsync(database, post, backward, cancellationToken);
        await lab.PageDuringTheRenameAsync(backward);

        // Act
        var first = await lab.PageAsync(null);

        // Assert
        Assert.Equal(
            5,
            first
                .Body
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task Get_Member_ReturnsItsVersionAsTheEntityTag(
        int databaseLevel,
        int efLevel,
        bool post,
        bool backward
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CursorLab.StartAsync(database, post, backward, cancellationToken);

        // Act
        var reply = await lab.Host.CallAsync(HttpMethod.Get, "Users/" + lab.MemberId);

        // Assert
        Assert.Equal(CursorLab.Version(reply.Body), reply.ETag?.ToString());
    }
}
