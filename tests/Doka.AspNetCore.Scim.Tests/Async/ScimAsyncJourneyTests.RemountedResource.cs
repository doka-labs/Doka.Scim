using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<bool, bool, string> RemountedResultReads { get; } = new(
        new[] { (true, false), (false, false), (true, true), (false, true) }.SelectMany(row
            => new[] { "GET", "HEAD" }.Select(method => (row.Item1, row.Item2, method))));

    [Theory]
    [InlineData(true, false, 0, null)]
    [InlineData(false, false, 0, null)]
    [InlineData(true, true, 1, 201)]
    [InlineData(false, true, 1, 201)]
    public async Task Worker_UserCollectionRemounted_NeitherRunsNorUndoesThePost(
        bool changeEndpoint,
        bool completedBeforeRemount,
        int stored,
        int? status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var post = await RemountPendingUserPostAsync(changeEndpoint, completedBeforeRemount, cancellationToken);

        // Act
        await post.Progress.MaintenanceCycles.Task.WaitAsync(cancellationToken);

        // Assert
        await using var scope = App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            stored,
            await db
                .Set<ScimResourceRecord>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            stored,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            status,
            await db
                .Set<ScimAsyncOperation>()
                .Select(row => EF.Property<int?>(row, "Status"))
                .SingleAsync(cancellationToken));
    }

    [Theory]
    [MemberData(nameof(RemountedResultReads))]
    public async Task ReadAsyncResult_WhileTheUserCollectionIsRemounted_Returns404WithoutASignedResult(
        bool changeEndpoint,
        bool completedBeforeRemount,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var post = await RemountPendingUserPostAsync(changeEndpoint, completedBeforeRemount, cancellationToken);
        await post.Progress.MaintenanceCycles.Task.WaitAsync(cancellationToken);

        // Act
        using var denied = await SendAsync(new HttpMethod(method), post.ResultPath, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.NotEqual("application/secevent+jwt", denied.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task GetAsyncResult_OriginalUserCollectionRestored_CompletesTheOriginalPost(
        bool changeEndpoint,
        bool completedBeforeRemount
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var post = await RestoreRemountedUserPostAsync(changeEndpoint, completedBeforeRemount, cancellationToken);

        // Act
        var signed = await ResultAsync(post.ResultPath, cancellationToken);

        // Assert
        var claims = await ScimSetCodec.VerifyAsync(signed, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            post.Transaction,
            claims
                .GetProperty("txn")
                .GetString());

        var completed = claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        Assert.Equal(
            "201",
            completed
                .GetProperty("status")
                .GetString());

        var response = completed.GetProperty("response");
        Assert.Equal(
            "pinned-account",
            response
                .GetProperty("userName")
                .GetString());

        var id = response
            .GetProperty("id")
            .GetString();

        Assert.Equal(
            "/Users/" + id,
            claims
                .GetProperty("sub_id")
                .GetProperty("uri")
                .GetString());

        Assert.Equal(
            Authority.Issuer + "/Users/" + id,
            completed
                .GetProperty("location")
                .GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetAsyncResult_PostCompletedBeforeTheRemount_ReturnsTheTokenIssuedBeforeIt(
        bool changeEndpoint
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var post = await RestoreRemountedUserPostAsync(changeEndpoint, true, cancellationToken);

        // Act
        var signed = await ResultAsync(post.ResultPath, cancellationToken);

        // Assert
        Assert.Equal(post.SignedBeforeRemount, signed);
    }

    [Theory]
    [MemberData(nameof(RemountedResultReads))]
    public async Task ReadAsyncResult_UserCollectionRemountedAgainAfterTheCompletion_Returns404WithoutASignedResult(
        bool changeEndpoint,
        bool completedBeforeRemount,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var post = await RestoreRemountedUserPostAsync(changeEndpoint, completedBeforeRemount, cancellationToken);
        await ResultAsync(post.ResultPath, cancellationToken);
        await RestartWithUserMountAsync(post.Replacement, cancellationToken);

        // Act
        using var denied = await SendAsync(new HttpMethod(method), post.ResultPath, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.NotEqual("application/secevent+jwt", denied.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task GetAsyncResult_SecondRemountUndone_ReturnsTheSameTokenForTheOnlyStoredUser(
        bool changeEndpoint,
        bool completedBeforeRemount
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var post = await RestoreRemountedUserPostAsync(changeEndpoint, completedBeforeRemount, cancellationToken);
        var signed = await ResultAsync(post.ResultPath, cancellationToken);
        await RestartWithUserMountAsync(post.Replacement, cancellationToken);
        await RestartWithUserMountAsync(null, cancellationToken);

        // Act
        var again = await ResultAsync(post.ResultPath, cancellationToken);

        // Assert
        Assert.Equal(signed, again);
        var id = (await ScimSetCodec.VerifyAsync(signed, Authority.Issuer, Authority.Audience, _authority.Key))
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse)
            .GetProperty("response")
            .GetProperty("id")
            .GetString();

        await using var verify = App.Services.CreateAsyncScope();
        var store = verify.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            id,
            await store
                .Set<ScimResourceRecord>()
                .Select(row => row.Id)
                .SingleAsync(cancellationToken));

        Assert.Equal(
            id,
            await store
                .Set<ScimJournalEntry>()
                .Select(row => row.ResourceId)
                .SingleAsync(cancellationToken));
    }

    private static ScimResourceTypeDefinition RemountedUserType(
        bool changeEndpoint
    )
    {
        var original = ScimIdentityResourceTypes.User;

        return changeEndpoint
            ? new ScimResourceTypeDefinition(original.Name, "/People", original.BaseSchema, original.Extensions)
            : new ScimResourceTypeDefinition(
                original.Name,
                original.Endpoint,
                new ScimSchemaDefinition(
                    "urn:example:replacement:User",
                    "User",
                    [
                        new ScimAttributeDefinition("userName", ScimAttributeType.Text, required: true),
                    ]));
    }

    /// <summary>
    /// Accepts a deferred user creation (and completes it first when asked), then restarts with the user collection
    /// remounted to another endpoint or base schema and a SQL observer that reports finished maintenance cycles.
    /// </summary>
    private async Task<RemountedUserPost> RemountPendingUserPostAsync(
        bool changeEndpoint,
        bool completedBeforeRemount,
        CancellationToken cancellationToken
    )
    {
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(
                """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"pinned-account"}
                """) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, accepted.StatusCode);
        var transaction = accepted
            .Headers
            .GetValues("Set-Txn")
            .Single();

        var resultPath = "AsyncResults/" + transaction;
        string? signedBeforeRemount = null;
        if (completedBeforeRemount)
        {
            _authority.CanRun = true;
            signedBeforeRemount = await ResultAsync(resultPath, cancellationToken);
        }

        var replacement = RemountedUserType(changeEndpoint);
        var progress = new PendingWorkerSql();
        await RestartWithUserMountAsync(replacement, progress, cancellationToken);

        return new RemountedUserPost(transaction, resultPath, signedBeforeRemount, replacement, progress);
    }

    private async Task<RemountedUserPost> RestoreRemountedUserPostAsync(
        bool changeEndpoint,
        bool completedBeforeRemount,
        CancellationToken cancellationToken
    )
    {
        var post = await RemountPendingUserPostAsync(changeEndpoint, completedBeforeRemount, cancellationToken);
        await post.Progress.MaintenanceCycles.Task.WaitAsync(cancellationToken);
        await RestartWithUserMountAsync(null, cancellationToken);

        return post;
    }

    private Task RestartWithUserMountAsync(
        ScimResourceTypeDefinition? type,
        CancellationToken cancellationToken
    ) => RestartWithUserMountAsync(type, null, cancellationToken);

    private async Task RestartWithUserMountAsync(
        ScimResourceTypeDefinition? type,
        PendingWorkerSql? observer,
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        _authority.UserAsyncBinding = type;
        _authority.CanRun = true;
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder =>
                {
                    if (observer is not null)
                    {
                        builder.Services.AddDbContext<Host>(options => options.AddInterceptors(observer));
                    }
                },
                MountedUser = type,
            },
            cancellationToken);
    }

    private sealed record RemountedUserPost(
        string Transaction,
        string ResultPath,
        string? SignedBeforeRemount,
        ScimResourceTypeDefinition Replacement,
        PendingWorkerSql Progress
    );
}
