using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string GroupCoreSchema = "urn:ietf:params:scim:schemas:core:2.0:Group";

    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 0)]
    [InlineData(true, true, 1)]
    public async Task Worker_MemberTargetRemountedBeforeTheRun_LeavesTheSiteWritePendingAndUncommitted(
        bool patch,
        bool atCommit,
        int siteEntries
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var write = await ArrangeRemountedSiteWriteAsync(patch, atCommit, cancellationToken);

        // Act
        await write.Progress.MaintenanceCycles.Task.WaitAsync(cancellationToken);

        // Assert
        await using var lifetime = App.Services.CreateAsyncScope();
        var db = lifetime.ServiceProvider.GetRequiredService<Host>();
        Assert.Null(
            await db
                .Set<ScimAsyncOperation>()
                .Select(row => EF.Property<int?>(row, "Status"))
                .SingleAsync(cancellationToken));

        Assert.Equal(
            siteEntries,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(row => row.ResourceType == "Site", cancellationToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Worker_MemberTargetRemountedAtCommit_RemountsOnlyAfterTheSiteWasSaved(
        bool patch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var write = await ArrangeRemountedSiteWriteAsync(patch, true, cancellationToken);

        // Act
        await write.Progress.MaintenanceCycles.Task.WaitAsync(cancellationToken);

        // Assert
        Assert.True(write.Change.Saved);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetSite_PatchPendingAfterTheMemberTargetRemount_HasNoMembers(
        bool atCommit
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var write = await ArrangeRemountedSiteWriteAsync(true, atCommit, cancellationToken);
        await write.Progress.MaintenanceCycles.Task.WaitAsync(cancellationToken);

        // Act
        using var before = await SendAsync(HttpMethod.Get, write.Route, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        var prior = await ReadAsync(before, cancellationToken);
        Assert.False(prior.TryGetProperty("members", out var members) && members.GetArrayLength() > 0);
    }

    [Theory]
    [InlineData(false, false, "201")]
    [InlineData(true, false, "200")]
    [InlineData(false, true, "201")]
    [InlineData(true, true, "200")]
    public async Task GetAsyncResult_OriginalMemberTargetRestored_CompletesTheSiteWrite(
        bool patch,
        bool atCommit,
        string status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var write = await ArrangeRestoredSiteWriteAsync(patch, atCommit, cancellationToken);

        // Act
        var completion = await ReadSignedCompletionAsync("AsyncResults/" + write.Txn, cancellationToken);

        // Assert
        Assert.Equal(
            status,
            completion
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 2)]
    [InlineData(false, true, 1)]
    [InlineData(true, true, 2)]
    public async Task GetSite_AfterTheRestoredWrite_KeepsTheOriginalMemberReference(
        bool patch,
        bool atCommit,
        int journal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var write = await ArrangeRestoredSiteWriteAsync(patch, atCommit, cancellationToken);
        var claims = await ScimSetCodec.VerifyAsync(
            await ResultAsync("AsyncResults/" + write.Txn, cancellationToken),
            Authority.Issuer,
            Authority.Audience,
            _authority.Key);

        var subject = claims
            .GetProperty("sub_id")
            .GetProperty("uri")
            .GetString();

        // Act
        using var get = await SendAsync(HttpMethod.Get, "/membership-worker" + subject, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var saved = Assert.Single(
            (await ReadAsync(get, cancellationToken))
            .GetProperty("members")
            .EnumerateArray());

        Assert.Equal(
            "nested/Teams/" + write.MemberId,
            saved
                .GetProperty("$ref")
                .GetString());

        await using var lifetime = App.Services.CreateAsyncScope();
        Assert.Equal(
            journal,
            await lifetime
                .ServiceProvider
                .GetRequiredService<Host>()
                .Set<ScimJournalEntry>()
                .CountAsync(row => row.ResourceType == "Site", cancellationToken));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task GetAsyncResult_RestoredSiteWriteReadAgain_ReturnsTheSameToken(
        bool patch,
        bool atCommit
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var write = await ArrangeRestoredSiteWriteAsync(patch, atCommit, cancellationToken);
        var signed = await ResultAsync("AsyncResults/" + write.Txn, cancellationToken);

        // Act
        var again = await ResultAsync("AsyncResults/" + write.Txn, cancellationToken);

        // Assert
        Assert.Equal(signed, again);
    }

    private static Dictionary<string, string> NestedTeamMember(
        string? memberId
    ) => new()
    {
        ["type"] = "Group",
        ["$ref"] = "nested/Teams/" + memberId,
    };

    private static ScimResourceCatalog RemountedSiteTargets() => new(
        [s_workerSite, new ScimResourceTypeDefinition("Group", "/OtherTeams", ScimIdentitySchemas.Group)]);

    private async Task<string?> CreateNestedTeamAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "/membership-worker/nested/Teams",
            $$"""{"schemas":["{{GroupCoreSchema}}"],"displayName":"Team"}""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);

        return (await ReadAsync(created, cancellationToken))
            .GetProperty("id")
            .GetString();
    }

    /// <summary>
    /// Queues a deferred site create or member patch against a nested team, then restarts with the member targets
    /// remounted elsewhere, either from the start or right after the worker saved the site.
    /// </summary>
    private async Task<RemountedSiteWrite> ArrangeRemountedSiteWriteAsync(
        bool patch,
        bool atCommit,
        CancellationToken cancellationToken,
        TimeSpan? retryLifetime = null
    )
    {
        var memberId = await CreateNestedTeamAsync(cancellationToken);
        var member = NestedTeamMember(memberId);
        var route = "/membership-worker/Sites";
        if (patch)
        {
            using var seed = await SendAsync(
                HttpMethod.Post,
                route,
                $$"""{"schemas":["{{GroupCoreSchema}}"],"displayName":"Office"}""",
                cancellationToken);

            RequireOutcome(HttpStatusCode.Created, seed.StatusCode);
            route += "/"
                + (await ReadAsync(seed, cancellationToken))
                .GetProperty("id")
                .GetString();
        }

        var body = patch
            ? JsonSerializer.Serialize(
                new
                {
                    schemas = s_patchSchemas,
                    Operations = new[]
                    {
                        new
                        {
                            op = "add",
                            path = "members",
                            value = new[] { member },
                        },
                    },
                })
            : JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { GroupCoreSchema },
                    displayName = "Office",
                    members = new[] { member },
                });

        using var submitted = await SendAsync(
            patch
                ? HttpMethod.Patch
                : HttpMethod.Post,
            route,
            new AsyncSend(body) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, submitted.StatusCode);
        var txn = submitted
            .Headers
            .GetValues("Set-Txn")
            .Single();

        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        var remounted = RemountedSiteTargets();
        var change = new ChangeSiteTargetAfterSave(() => _authority.SiteTargets = remounted);
        var progress = new PendingWorkerSql();
        _authority.SiteTargets = atCommit
            ? null
            : remounted;

        _authority.CanRun = true;
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder =>
                {
                    if (retryLifetime is { } lifetime)
                    {
                        AddRetryLifetime(builder.Services, lifetime);
                    }

                    builder.Services.AddDbContext<Host>(options =>
                    {
                        options.AddInterceptors(progress);
                        if (atCommit)
                        {
                            options.AddInterceptors(change);
                        }
                    });
                },
            },
            cancellationToken);

        return new RemountedSiteWrite(txn, route, memberId, change, progress);
    }

    private async Task<RemountedSiteWrite> ArrangeRestoredSiteWriteAsync(
        bool patch,
        bool atCommit,
        CancellationToken cancellationToken
    )
    {
        var write = await ArrangeRemountedSiteWriteAsync(patch, atCommit, cancellationToken);
        await write.Progress.MaintenanceCycles.Task.WaitAsync(cancellationToken);
        _authority.SiteTargets = null;

        return write;
    }

    private sealed record RemountedSiteWrite(
        string Txn,
        string Route,
        string? MemberId,
        ChangeSiteTargetAfterSave Change,
        PendingWorkerSql Progress
    );

    private sealed class ChangeSiteTargetAfterSave : SaveChangesInterceptor
    {
        private readonly Action _change;

        private int _fired;

        public ChangeSiteTargetAfterSave(
            Action change
        )
        {
            _change = change;
        }

        internal bool Saved => Volatile.Read(ref _fired) != 0;

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData data,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (data.Context?.Database.CurrentTransaction is not null
                && data
                    .Context
                    .ChangeTracker
                    .Entries<ScimJournalEntry>()
                    .Any(row => row is { State: EntityState.Added, Entity.ResourceType: "Site" })
                && Interlocked.Exchange(ref _fired, 1) == 0)
            {
                _change();
            }

            return ValueTask.FromResult(result);
        }
    }
}
