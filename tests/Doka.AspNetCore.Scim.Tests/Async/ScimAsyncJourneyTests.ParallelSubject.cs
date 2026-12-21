using System.Globalization;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string FederatedSubject = "federated-subject";

    private static readonly (string Tenant, string Source, string ResourceType, bool Claimed)[] s_subjectClaimScopes =
    [
        ("tenant", "source", "User", true),
        ("second", "source", "User", false),
        ("tenant", "second", "User", false),
        ("tenant", "source", "Group", false),
    ];

    public static TheoryData<bool, string, string, string, bool> SubjectClaimScopes { get; } = SubjectClaimScopeRows();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostMe_ParallelHostsWithDistinctNamesAndActors_CreateTheSubjectOnce(
        bool deferred
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var firstClient = await StartParallelSubjectHostAsync(cancellationToken);

        // Act
        var statuses = await RaceForSubjectAsync(firstClient, deferred, cancellationToken);

        // Assert
        Assert.Single(statuses, code => code == 201);
        Assert.Single(statuses, code => code == 404);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostMe_ParallelHostsWithDistinctNamesAndActors_StoreAndJournalOneUser(
        bool deferred
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var firstClient = await StartParallelSubjectHostAsync(cancellationToken);

        // Act
        await RaceForSubjectAsync(firstClient, deferred, cancellationToken);

        // Assert
        await using var di = App.Services.CreateAsyncScope();
        var db = di.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            1,
            await db
                .Set<ScimUser>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            1,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    [Theory]
    [MemberData(nameof(SubjectClaimScopes))]
    public async Task FindSubjectResourceIdAsync_ClaimedByParallelHosts_FindsTheClaimOnlyInItsScopeAndResourceType(
        bool deferred,
        string tenant,
        string source,
        string resourceType,
        bool claimed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ClaimSubjectInParallelAsync(deferred, cancellationToken);
        await using var di = App.Services.CreateAsyncScope();
        var store = di.ServiceProvider.GetRequiredService<IScimSubjectCreationStore>();

        // Act
        var found = await store.FindSubjectResourceIdAsync(
            new ScimProvisioningScope(tenant, source, "admin"),
            FederatedSubject,
            resourceType == "Group"
                ? ScimIdentityResourceTypes.Group
                : ScimIdentityResourceTypes.User,
            cancellationToken);

        // Assert
        Assert.Equal(claimed, found is not null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostMe_IfMatchWildcardAfterTheParallelClaim_Returns404(
        bool deferred
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ClaimSubjectInParallelAsync(deferred, cancellationToken);

        // Act
        using var separated = await SendAsync(
            HttpMethod.Post,
            "Me",
            new AsyncSend(SubjectInput("disconnected")) { Condition = "*" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, separated.StatusCode);
    }

    [Theory]
    [InlineData(false, "other-tenant")]
    [InlineData(false, "other-source")]
    [InlineData(true, "other-tenant")]
    [InlineData(true, "other-source")]
    public async Task PostMe_OtherProvisioningScopeAfterTheParallelClaim_CreatesItsOwnSubject(
        bool deferred,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ClaimSubjectInParallelAsync(deferred, cancellationToken);

        // Act
        using var independent = await SendAsync(
            HttpMethod.Post,
            "Me",
            new AsyncSend(SubjectInput("scoped")) { Actor = actor },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, independent.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeleteUser_ClaimedSubject_ReleasesTheSubjectClaim(
        bool deferred
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var winner = await ClaimSubjectInParallelAsync(deferred, cancellationToken);

        // Act
        using var deleted = await SendAsync(HttpMethod.Delete, "Users/" + winner, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Null(await FindFederatedSubjectAsync(cancellationToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostMe_UserNameOfAnUnclaimedUserAfterTheRelease_Returns409(
        bool deferred
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ReleaseClaimedSubjectAsync(deferred, cancellationToken);
        await CreateUnclaimedUserAsync("taken", cancellationToken);

        // Act
        using var conflict = await SendAsync(HttpMethod.Post, "Me", SubjectInput("taken"), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostMe_IfNoneMatchWildcardAfterTheReleaseAndTheConflictingUserIsGone_CreatesTheSubject(
        bool deferred
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ReleaseClaimedSubjectAsync(deferred, cancellationToken);
        var unclaimed = await CreateUnclaimedUserAsync("taken", cancellationToken);
        using var conflict = await SendAsync(HttpMethod.Post, "Me", SubjectInput("taken"), cancellationToken);
        RequireOutcome(HttpStatusCode.Conflict, conflict.StatusCode);
        using var removeUnclaimed = await SendAsync(HttpMethod.Delete, "Users/" + unclaimed, cancellationToken);
        RequireOutcome(HttpStatusCode.NoContent, removeUnclaimed.StatusCode);

        // Act
        using var renewed = await SendAsync(
            HttpMethod.Post,
            "Me",
            new AsyncSend(SubjectInput("renewed")) { NoneMatch = "*" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, renewed.StatusCode);
    }

    private static TheoryData<bool, string, string, string, bool> SubjectClaimScopeRows()
    {
        var data = new TheoryData<bool, string, string, string, bool>();
        foreach (var deferred in new[] { false, true })
        {
            foreach (var (tenant, source, resourceType, claimed) in s_subjectClaimScopes)
            {
                data.Add(deferred, tenant, source, resourceType, claimed);
            }
        }

        return data;
    }

    private static string SubjectInput(
        string name
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimIdentitySchemas.User.Id },
            userName = name,
        });

    /// <summary>
    /// Starts a second host on the same store, keeps the first one running for the race, and makes both wait until each
    /// has reached the subject registration.
    /// </summary>
    private async Task<HttpClient> StartParallelSubjectHostAsync(
        CancellationToken cancellationToken
    )
    {
        var firstClient = await StartSecondHostAsync(cancellationToken);
        var reached = 0;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _authority.AliasKey = FederatedSubject;
        _authority.WaitForRegistrations = () =>
        {
            if (Interlocked.Increment(ref reached) == 2)
            {
                ready.TrySetResult();
            }

            return ready.Task.WaitAsync(cancellationToken);
        };

        return firstClient;
    }

    /// <summary>
    /// Posts two Me creations with distinct names and actors through both hosts at once and returns their final
    /// statuses, read from the signed completions when the requests are deferred.
    /// </summary>
    private async Task<int[]> RaceForSubjectAsync(
        HttpClient firstClient,
        bool deferred,
        CancellationToken cancellationToken
    )
    {
        var responses = await Task.WhenAll(
            SendAsync(
                HttpMethod.Post,
                "Me",
                new AsyncSend(SubjectInput("north"))
                {
                    Async = deferred,
                    Actor = "first-agent",
                    NoneMatch = "*",
                    Client = firstClient,
                },
                cancellationToken),
            SendAsync(
                HttpMethod.Post,
                "Me",
                new AsyncSend(SubjectInput("south"))
                {
                    Async = deferred,
                    Actor = "second-agent",
                    NoneMatch = "*",
                },
                cancellationToken));

        string[] actors = ["first-agent", "second-agent"];
        var statuses = new int[2];
        _authority.CanRun = true;
        for (var i = 0; i < responses.Length; i++)
        {
            using var response = responses[i];
            statuses[i] = deferred
                ? await ReadCompletionStatusAsync(response, actors[i], cancellationToken)
                : (int)response.StatusCode;
        }

        return statuses;
    }

    private async Task<int> ReadCompletionStatusAsync(
        HttpResponseMessage accepted,
        string actor,
        CancellationToken cancellationToken
    )
    {
        var txn = accepted
            .Headers
            .GetValues("Set-Txn")
            .Single();

        var token = await ResultAsync("AsyncResults/" + txn, actor, cancellationToken);
        var claims = await ScimSetCodec.VerifyAsync(token, Authority.Issuer, Authority.Audience, _authority.Key);

        return int.Parse(
            Assert.IsType<string>(
                claims
                    .GetProperty("events")
                    .GetProperty(ScimEventUris.AsyncResponse)
                    .GetProperty("status")
                    .GetString(),
                exactMatch: false),
            CultureInfo.InvariantCulture);
    }

    private async Task<string> ClaimSubjectInParallelAsync(
        bool deferred,
        CancellationToken cancellationToken
    )
    {
        var firstClient = await StartParallelSubjectHostAsync(cancellationToken);
        var statuses = await RaceForSubjectAsync(firstClient, deferred, cancellationToken);
        RequireOutcome(1, statuses.Count(code => code == 201));
        var winner = await FindFederatedSubjectAsync(cancellationToken);
        if (winner is null)
        {
            throw new InvalidOperationException("The arranged value winner is missing.");
        }

        return winner;
    }

    private async Task ReleaseClaimedSubjectAsync(
        bool deferred,
        CancellationToken cancellationToken
    )
    {
        var winner = await ClaimSubjectInParallelAsync(deferred, cancellationToken);
        using var deleted = await SendAsync(HttpMethod.Delete, "Users/" + winner, cancellationToken);
        RequireOutcome(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    private async Task<string?> CreateUnclaimedUserAsync(
        string name,
        CancellationToken cancellationToken
    )
    {
        using var ordinary = await SendAsync(HttpMethod.Post, "Users", SubjectInput(name), cancellationToken);
        RequireOutcome(HttpStatusCode.Created, ordinary.StatusCode);

        return (await ReadAsync(ordinary, cancellationToken))
            .GetProperty("id")
            .GetString();
    }

    private async Task<string?> FindFederatedSubjectAsync(
        CancellationToken cancellationToken
    )
    {
        await using var di = App.Services.CreateAsyncScope();

        return await di
            .ServiceProvider
            .GetRequiredService<IScimSubjectCreationStore>()
            .FindSubjectResourceIdAsync(
                new ScimProvisioningScope("tenant", "source", "admin"),
                FederatedSubject,
                ScimIdentityResourceTypes.User,
                cancellationToken);
    }
}
