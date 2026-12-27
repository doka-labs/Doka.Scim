using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 0)]
    [InlineData(true, true, 1)]
    public async Task Worker_MemberTargetStillRemountedBeyondTheRetryLifetime_CompletesWith500AndCommitsNothing(
        bool patch,
        bool atCommit,
        int siteEntries
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var write = await ArrangeRemountedSiteWriteAsync(
            patch,
            atCommit,
            cancellationToken,
            TimeSpan.FromMilliseconds(1));

        // Act
        var completion = await ReadSignedCompletionAsync("AsyncResults/" + write.Txn, cancellationToken);

        // Assert
        Assert.Equal("500", CompletionStatus(completion));
        await using var lifetime = App.Services.CreateAsyncScope();
        Assert.Equal(
            siteEntries,
            await lifetime
                .ServiceProvider
                .GetRequiredService<Host>()
                .Set<ScimJournalEntry>()
                .CountAsync(row => row.ResourceType == "Site", cancellationToken));
    }

    // WHY: RFC 9967 section 2.5.1.2 requires a completion event for each operation of a Bulk request.
    [Theory]
    [InlineData(BulkWithAPassword, 2)]
    [InlineData(CycleWithAPassword, 3)]
    public async Task Worker_BulkCatalogStillChangedBeyondTheRetryLifetime_CompletesEveryPartWith500(
        string scenario,
        int parts
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, body) = DeferredPasswordRequest(scenario);
        var directory = "AsyncResults/" + await AcceptAsync(target, body, cancellationToken);
        await RestartWithFailureAsync(
            services => services.AddSingleton<IScimAsyncAuthority>(new MovedGroupAuthority(_authority)),
            TimeSpan.FromMilliseconds(1),
            cancellationToken);

        _authority.CanRun = true;

        // Act
        List<string?> statuses = [];
        for (var i = 0; i < parts; i++)
        {
            var part = directory + "/" + i.ToString(CultureInfo.InvariantCulture);
            statuses.Add(CompletionStatus(await ReadSignedCompletionAsync(part, cancellationToken)));
        }

        // Assert
        Assert.Equal(Enumerable.Repeat("500", parts), statuses);
    }

    private static void AddRetryLifetime(
        IServiceCollection services,
        TimeSpan retryLifetime
    ) => services.AddSingleton(
        new ScimAsyncOptions
        {
            WorkerInterval = TimeSpan.FromMilliseconds(50),
            RetryDelay = s_promptRetry,
            MaximumRetryDelay = s_promptRetry,
            RetryLifetime = retryLifetime,
        });

    /// <summary>Grants executions under a reference catalog whose group collection moved.</summary>
    private sealed class MovedGroupAuthority : IScimAsyncAuthority
    {
        private static readonly ScimResourceCatalog s_moved = new(
        [
            ScimIdentityResourceTypes.User,
            new ScimResourceTypeDefinition("Group", "/OtherGroups", ScimIdentitySchemas.Group),
        ]);

        private readonly Authority _host;

        internal MovedGroupAuthority(
            Authority host
        )
        {
            _host = host;
        }

        public Task<ClaimsPrincipal?> RestoreAsync(
            ScimProvisioningScope original,
            CancellationToken cancellationToken
        ) => _host.RestoreAsync(original, cancellationToken);

        public Task<ScimProvisioningScope?> IdentifyAsync(
            ClaimsPrincipal caller,
            CancellationToken cancellationToken
        ) => _host.IdentifyAsync(caller, cancellationToken);

        public async Task<ScimAsyncGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string resourceType,
            string method,
            string? resourceId,
            bool historicalResult,
            CancellationToken cancellationToken
        )
        {
            var grant = await _host.ResolveAsync(
                caller,
                resourceType,
                method,
                resourceId,
                historicalResult,
                cancellationToken);

            return grant is null || historicalResult
                ? grant
                : grant with { Scope = grant.Scope.WithReferenceCatalog(s_moved) };
        }
    }
}
