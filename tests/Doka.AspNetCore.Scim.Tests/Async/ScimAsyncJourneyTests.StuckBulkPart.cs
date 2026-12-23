using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

// WHY: RFC 7644 section 3.7 requires the provider to perform as many changes as possible and to disregard partial
// failures. A part that no grant lets the worker complete must therefore not hold the later ones.
public sealed partial class ScimAsyncJourneyTests
{
    /// <summary>What the host answers when the worker asks for the grant of a user write.</summary>
    public enum UserAnswer
    {
        Grant,
        Nothing,
        Exception,
        Denial,
    }

    private const string StuckUser = """
        {"method":"POST","path":"/Users","bulkId":"u","data":{
        "schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"stuck"}}
        """;

    private const string IndependentGroup = """
        {"method":"POST","path":"/Groups","bulkId":"g","data":{
        "schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"independent"}}
        """;

    private const string DependentGroup = """
        {"method":"POST","path":"/Groups","bulkId":"d","data":{
        "schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"dependent",
        "members":[{"value":"bulkId:u"}]}}
        """;

    [Theory(Timeout = AttemptLimit)]
    [InlineData(UserAnswer.Nothing, null, "201", "400")]
    [InlineData(UserAnswer.Nothing, 1, "424", "424")]
    [InlineData(UserAnswer.Exception, null, "201", "400")]
    public async Task Worker_EarlierPartWithoutAGrantBeyondTheRetryLifetime_DecidesTheLaterParts(
        UserAnswer users,
        int? failOnErrors,
        string independent,
        string dependent
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (directory, _) = await SubmitStuckBulkAsync(
            [StuckUser, IndependentGroup, DependentGroup],
            failOnErrors,
            cancellationToken,
            users);

        // Act
        var second = await ReadSignedCompletionAsync(directory + "/1", cancellationToken);
        var third = await ReadSignedCompletionAsync(directory + "/2", cancellationToken);

        // Assert
        Assert.Equal(independent, CompletionStatus(second));
        Assert.Equal(dependent, CompletionStatus(third));
    }

    [Fact(Timeout = AttemptLimit)]
    public async Task GetBulkChild_PartWithoutAGrantAfterALaterPartRan_StaysPending()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (directory, _) = await SubmitStuckBulkAsync([StuckUser, IndependentGroup], null, cancellationToken);
        await ReadSignedCompletionAsync(directory + "/1", cancellationToken);

        // Act
        using var stuck = await SendAsync(HttpMethod.Get, directory + "/0", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, stuck.StatusCode);
    }

    [Fact(Timeout = AttemptLimit)]
    public async Task Worker_GrantReturnsAfterALaterPartWrote_CompletesWith409AndWritesNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (directory, authority) = await SubmitStuckBulkAsync([StuckUser, IndependentGroup], null, cancellationToken);

        await ReadSignedCompletionAsync(directory + "/1", cancellationToken);

        // Act
        authority.Users = UserAnswer.Grant;
        var late = await ReadSignedCompletionAsync(directory + "/0", cancellationToken);

        // Assert
        Assert.Equal("409", CompletionStatus(late));
        await using var lifetime = App.Services.CreateAsyncScope();
        Assert.Equal(
            0,
            await lifetime
                .ServiceProvider
                .GetRequiredService<Host>()
                .Set<ScimJournalEntry>()
                .CountAsync(row => row.ResourceType == "User", cancellationToken));
    }

    [Fact(Timeout = AttemptLimit)]
    public async Task Worker_GrantReturnsAfterALaterPartWasRefusedBecauseOfIt_CompletesWith409()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (directory, authority) = await SubmitStuckBulkAsync([StuckUser, DependentGroup], null, cancellationToken);

        await ReadSignedCompletionAsync(directory + "/1", cancellationToken);

        // Act
        authority.Users = UserAnswer.Grant;
        var late = await ReadSignedCompletionAsync(directory + "/0", cancellationToken);

        // Assert
        Assert.Equal("409", CompletionStatus(late));
    }

    [Fact(Timeout = AttemptLimit)]
    public async Task Worker_GrantReturnsAfterALaterPartFailedOnItsOwn_CompletesTheWrite()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (directory, authority) = await SubmitStuckBulkAsync(
            [StuckUser, IndependentGroup],
            null,
            cancellationToken,
            deniesGroups: true);

        var denied = await ReadSignedCompletionAsync(directory + "/1", cancellationToken);

        // Act
        authority.Users = UserAnswer.Grant;
        var late = await ReadSignedCompletionAsync(directory + "/0", cancellationToken);

        // Assert
        Assert.Equal("403", CompletionStatus(denied));
        Assert.Equal("201", CompletionStatus(late));
    }

    [Fact(Timeout = AttemptLimit)]
    public async Task Worker_EarlierPartDeniedForGoodBeyondTheRetryLifetime_CompletesBoth()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (directory, _) = await SubmitStuckBulkAsync(
            [StuckUser, IndependentGroup],
            null,
            cancellationToken,
            UserAnswer.Denial);

        // Act
        var group = await ReadSignedCompletionAsync(directory + "/1", cancellationToken);
        var user = await ReadSignedCompletionAsync(directory + "/0", cancellationToken);

        // Assert
        Assert.Equal("403", CompletionStatus(user));
        Assert.Equal("201", CompletionStatus(group));
    }

    [Fact(Timeout = AttemptLimit)]
    public async Task Worker_StuckPartMovedInFrontOfItsReference_RefusesTheReferenceAndRunsTheOther()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (directory, _) = await SubmitStuckBulkAsync(
            [DependentGroup, StuckUser, IndependentGroup],
            null,
            cancellationToken);

        // Act
        var dependent = await ReadSignedCompletionAsync(directory + "/0", cancellationToken);
        var independent = await ReadSignedCompletionAsync(directory + "/2", cancellationToken);

        // Assert
        Assert.Equal("400", CompletionStatus(dependent));
        Assert.Equal("201", CompletionStatus(independent));
    }

    [Fact(Timeout = AttemptLimit)]
    public async Task Worker_EarlierPartWithoutAGrantWithinTheRetryLifetime_KeepsTheLaterPartWaiting()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (directory, _) = await SubmitStuckBulkAsync(
            [StuckUser, IndependentGroup],
            null,
            cancellationToken,
            retryLifetime: TimeSpan.FromHours(1));

        // WHY: The worker looks at the pending work in the order of acceptance, so the result of a request accepted
        // later proves that it looked at the Bulk parts before.
        var later = await AcceptAsync(
            "Groups",
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"later"}""",
            cancellationToken);

        await ReadSignedCompletionAsync("AsyncResults/" + later, cancellationToken);

        // Act
        using var waiting = await SendAsync(HttpMethod.Get, directory + "/1", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, waiting.StatusCode);
    }

    // WHY: After a long outage every part is older than the retry lifetime. A part that only waits for its turn still
    // decides the later ones by its own result.
    [Fact(Timeout = AttemptLimit)]
    public async Task Worker_EarlierPartOnlyWaitsForItsTurnBeyondTheRetryLifetime_KeepsTheOrder()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (directory, _) = await SubmitStuckBulkAsync(
            [DependentGroup, StuckUser],
            null,
            cancellationToken,
            UserAnswer.Grant);

        // Act
        var group = await ReadSignedCompletionAsync(directory + "/0", cancellationToken);
        var user = await ReadSignedCompletionAsync(directory + "/1", cancellationToken);

        // Assert
        Assert.Equal("201", CompletionStatus(group));
        Assert.Equal("201", CompletionStatus(user));
    }

    [Fact(Timeout = AttemptLimit)]
    public async Task Worker_CyclePartWithoutItsCollectionBeyondTheRetryLifetime_CompletesTheOtherWith409()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cycle = await SubmitMixedCycleAsync(cancellationToken, TimeSpan.FromMilliseconds(1));

        // Act
        var claims = await ReadMixedCycleCompletionAsync(cycle, 0, cancellationToken);

        // Assert
        Assert.Equal(
            "409",
            CompletionStatus(
                claims
                    .GetProperty("events")
                    .GetProperty(ScimEventUris.AsyncResponse)));
    }

    [Fact(Timeout = AttemptLimit)]
    public async Task Worker_CyclePartReturnsAfterTheOtherWasRefused_CompletesWith409AndWritesNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var cycle = await SubmitMixedCycleAsync(cancellationToken, TimeSpan.FromMilliseconds(1));
        await ReadMixedCycleCompletionAsync(cycle, 0, cancellationToken);

        // Act
        cycle.AsyncAuthority.Remounted = false;
        var claims = await ReadMixedCycleCompletionAsync(cycle, 1, cancellationToken);

        // Assert
        Assert.Equal(
            "409",
            CompletionStatus(
                claims
                    .GetProperty("events")
                    .GetProperty(ScimEventUris.AsyncResponse)));

        await using var lifetime = App.Services.CreateAsyncScope();
        Assert.Equal(
            0,
            await lifetime
                .ServiceProvider
                .GetRequiredService<Host>()
                .Set<ScimResourceRecord>()
                .CountAsync(cancellationToken));
    }

    /// <summary>
    /// Submits a deferred Bulk request and lets the worker run it, by default beyond the retry lifetime and while the
    /// host supplies no grant for user writes.
    /// </summary>
    private async Task<(string Directory, PartialAuthority Authority)> SubmitStuckBulkAsync(
        string[] operations,
        int? failOnErrors,
        CancellationToken cancellationToken,
        UserAnswer users = UserAnswer.Nothing,
        bool deniesGroups = false,
        TimeSpan? retryLifetime = null
    )
    {
        var limit = failOnErrors is { } errors
            ? FormattableString.Invariant($"\"failOnErrors\":{errors},")
            : string.Empty;

        var body = $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],{{limit}}
            "Operations":[{{string.Join(',', operations)}}]}
            """;

        var directory = "AsyncResults/" + await AcceptAsync("Bulk", body, cancellationToken);
        var authority = new PartialAuthority(_authority)
        {
            Users = users,
            DeniesGroups = deniesGroups,
        };

        await RestartWithFailureAsync(
            services => services.AddSingleton<IScimAsyncAuthority>(authority),
            retryLifetime ?? TimeSpan.FromMilliseconds(1),
            cancellationToken);

        _authority.CanRun = true;

        return (directory, authority);
    }

    /// <summary>Grants the writes of the test authority except those the case takes away.</summary>
    private sealed class PartialAuthority : IScimAsyncAuthority
    {
        private readonly Authority _host;

        internal volatile bool DeniesGroups;

        internal volatile UserAnswer Users;

        internal PartialAuthority(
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

        public Task<ScimAsyncGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string resourceType,
            string method,
            string? resourceId,
            bool historicalResult,
            CancellationToken cancellationToken
        )
        {
            if (!historicalResult
                && resourceType == "User"
                && Users == UserAnswer.Exception)
            {
                throw new InvalidOperationException("The identity records are unavailable.");
            }

            return !historicalResult && IsWithheld(resourceType)
                ? Task.FromResult<ScimAsyncGrant?>(null)
                : _host.ResolveAsync(caller, resourceType, method, resourceId, historicalResult, cancellationToken);
        }

        public Task<ScimAsyncGrant?> ConfirmExecutionDenialAsync(
            ScimProvisioningScope owner,
            string resourceType,
            string method,
            string subjectId,
            string transactionId,
            CancellationToken cancellationToken
        ) => resourceType == "User" && Users != UserAnswer.Denial
            ? Task.FromResult<ScimAsyncGrant?>(null)
            : _host.ResolveAsync(
                Authority.Principal(owner.ActorId),
                resourceType,
                method,
                subjectId,
                true,
                cancellationToken);

        private bool IsWithheld(
            string resourceType
        ) => resourceType == "User"
            ? Users != UserAnswer.Grant
            : DeniesGroups;
    }
}
