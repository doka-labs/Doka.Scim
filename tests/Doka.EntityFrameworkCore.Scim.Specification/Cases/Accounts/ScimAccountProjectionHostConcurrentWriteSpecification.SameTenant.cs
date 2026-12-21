namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Two users of one tenant that the host resolves to one account at the same time: the account keeps one live link
/// of that tenant, however the two transactions interleave.
/// </summary>
public abstract partial class ScimAccountProjectionHostConcurrentWriteSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task PostUser_ConcurrentUsersOfOneTenantForOneAccount_CreatesOnlyOne(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartProjectionHostAsync(databaseLevel, efLevel, cancellationToken, false);

        // Act
        var statuses = await host.RaceLinkedCreationsAsync(cancellationToken);

        // Assert
        Assert.Single(statuses, status => status == HttpStatusCode.Created);
    }

    [Theory]
    [DatabaseLines]
    public async Task PostUser_ConcurrentUsersOfOneTenantForOneAccount_KeepsOneLiveLinkOfTheTenant(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartProjectionHostAsync(databaseLevel, efLevel, cancellationToken, false);

        // Act
        await host.RaceLinkedCreationsAsync(cancellationToken);

        // Assert
        Assert.Equal(1, await host.CountLiveLinksAsync("tenant", cancellationToken));
    }

    private sealed partial class ProjectionHost
    {
        /// <summary>
        /// Creates two users of the owner source at once; both projections wait for each other after the host
        /// applied them, so both pass the link check before either commits.
        /// </summary>
        internal async Task<HttpStatusCode[]> RaceLinkedCreationsAsync(
            CancellationToken cancellationToken
        )
        {
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var arrivals = new int[1];
            _projection.BeforeLinkSave = async callbackCancellationToken =>
            {
                if (Interlocked.Increment(ref arrivals[0]) == 2)
                {
                    ready.TrySetResult();
                }

                await ready.Task.WaitAsync(callbackCancellationToken);
            };

            var first = CreateOwnerUserAsync("racer-a", cancellationToken);
            var second = CreateOwnerUserAsync("racer-b", cancellationToken);
            var both = Task.WhenAll(first, second);
            using var observation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var blocked = ScimLockWait.BlockedOrDoneAsync(_seed, both, observation.Token);

            // WHY: A creation that waits on a lock of the other cannot reach the host, and one that ended cannot
            // either; the held one then proceeds alone.
            await Task.WhenAny(ready.Task, blocked, Task.WhenAny(first, second));

            ready.TrySetResult();
            await EndObservationAsync(observation, blocked, cancellationToken);
            await both;
            _projection.BeforeLinkSave = null;
            using var a = await first;
            using var b = await second;

            return [a.StatusCode, b.StatusCode];
        }

        internal Task<int> CountLiveLinksAsync(
            string tenant,
            CancellationToken cancellationToken
        ) => _seed
            .Set<ScimAccountLink>()
            .AsNoTracking()
            .CountAsync(
                link => link.Tenant == tenant && link.AccountId != null && !link.Detached && !link.Deleted,
                cancellationToken);

        private Task<HttpResponseMessage> CreateOwnerUserAsync(
            string userName,
            CancellationToken cancellationToken
        ) => SendAsync(
            HttpMethod.Post,
            "owner",
            "Users",
            new
            {
                schemas = new[] { ScimIdentitySchemas.User.Id },
                userName,
            },
            null,
            cancellationToken);
    }
}
