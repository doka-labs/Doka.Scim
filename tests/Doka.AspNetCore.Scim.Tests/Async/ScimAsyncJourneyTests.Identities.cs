using System.Globalization;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string SharedId = "shared-id";
    private const string IssuedOnceId = "issued-once";
    private const string StandaloneEndpointId = "control %2F token";
    private const string PendingEndpointId = "pending % registration";

    private const string ReciprocalManagedBulk = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","path":"/Users","bulkId":"a","data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],"userName":"first",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"manager":{"value":"bulkId:b"}}}},
        {"method":"POST","path":"/Users","bulkId":"b","data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],"userName":"second",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"manager":{"value":"bulkId:a"}}}}]}
        """;

    private const string FallbackBulk = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","path":"/Users","bulkId":"new",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"fallback"}},
        {"method":"DELETE","path":"/Users/bulkId:missing"}]}
        """;

    private const string UnapprovedBulk = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","path":"/Users","bulkId":"new",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"unapproved"}}]}
        """;

    private const string SecondGroup = """{"schemas":"""
        + """["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"second"}""";

    private static readonly DateTimeOffset s_uuidVersion7Time = new(
        2026,
        1,
        2,
        3,
        4,
        5,
        TimeSpan.Zero);

    [Theory]
    [InlineData("other-tenant")]
    [InlineData("other-source")]
    public async Task PostUser_SameIdAndExternalIdInAnotherInventory_Returns201(
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithIdsAsync(() => new ScimResourceIdAllocator((_, _, _) => SharedId), cancellationToken);
        await CreateSharedIdUserAsync("original", cancellationToken);

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(SharedIdUser(actor)) { Actor = actor },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    }

    [Fact]
    public async Task DeleteUser_IdSharedWithOtherInventories_RemovesTheUserOfTheOriginalInventory()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateSharedIdUsersInThreeInventoriesAsync(cancellationToken);

        // Act
        using var deleted = await SendAsync(
            HttpMethod.Delete,
            "Users/" + SharedId,
            new AsyncSend { Actor = "original" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var read = await SendAsync(
            HttpMethod.Get,
            "Users/" + SharedId,
            new AsyncSend { Actor = "original" },
            cancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
    }

    [Theory]
    [InlineData("other-tenant")]
    [InlineData("other-source")]
    public async Task GetUser_IdSharedWithADeletedUserOfAnotherInventory_ReturnsItsOwnUser(
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateSharedIdUsersInThreeInventoriesAsync(cancellationToken);
        using var deleted = await SendAsync(
            HttpMethod.Delete,
            "Users/" + SharedId,
            new AsyncSend { Actor = "original" },
            cancellationToken);

        RequireOutcome(HttpStatusCode.NoContent, deleted.StatusCode);

        // Act
        using var read = await SendAsync(
            HttpMethod.Get,
            "Users/" + SharedId,
            new AsyncSend { Actor = actor },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var user = await ReadAsync(read, cancellationToken);
        Assert.Equal(
            SharedId,
            user
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            actor,
            user
                .GetProperty("userName")
                .GetString());

        Assert.Equal(
            "shared-client-id",
            user
                .GetProperty("externalId")
                .GetString());
    }

    [Fact]
    public async Task PostBulk_AsyncPreferenceWithoutAsyncSupport_ReturnsTheSynchronousResultWithoutATransaction()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithIdsAsync(
            () => new ScimResourceIdAllocator(new IdAllocationRecorder(_ => "committed-user").Allocate),
            cancellationToken);

        // Act
        using var bulk = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(FallbackBulk) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, bulk.StatusCode);
        Assert.False(bulk.Headers.Contains("Set-Txn"));
        var parts = BulkParts(await ReadAsync(bulk, cancellationToken));
        Assert.Equal(["201", "400"], parts.Select(PartStatus));
    }

    [Fact]
    public async Task PostBulk_SynchronousFallbackWithAFailedPart_AllocatesOnlyTheIdOfTheCommittedUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var recorder = new IdAllocationRecorder(call => call == 1
            ? "committed-user"
            : throw new InvalidOperationException());

        await RestartWithIdsAsync(() => new ScimResourceIdAllocator(recorder.Allocate), cancellationToken);

        // Act
        using var bulk = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(FallbackBulk) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(1, recorder.Calls);
        using var read = await SendAsync(HttpMethod.Get, "Users/committed-user", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostGroup_IdOfADeletedUserAfterARestart_Returns409WithoutATransaction(
        bool deferred
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ReserveIdThroughADeletedUserAsync(cancellationToken);

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            "Groups",
            new AsyncSend(SecondGroup) { Async = deferred },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(
            "uniqueness",
            (await ReadAsync(refused, cancellationToken))
            .GetProperty("scimType")
            .GetString());

        Assert.False(refused.Headers.Contains("Set-Txn"));
    }

    [Fact]
    public async Task GetGroup_IdOfADeletedUserRefusedForTheGroup_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ReserveIdThroughADeletedUserAsync(cancellationToken);
        using var refused = await SendAsync(HttpMethod.Post, "Groups", SecondGroup, cancellationToken);
        RequireOutcome(HttpStatusCode.Conflict, refused.StatusCode);

        // Act
        using var missing = await SendAsync(HttpMethod.Get, "Groups/" + IssuedOnceId, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task PostGroup_FreshIdAfterTheReservedOne_IsAcceptedWithATransaction()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ReserveIdThroughADeletedUserAsync(cancellationToken);
        await RestartWithIdsAsync(() => new ScimResourceIdAllocator((_, _, _) => "fresh-group-id"), cancellationToken);

        // Act
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Groups",
            new AsyncSend(SecondGroup) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.Single(accepted.Headers.GetValues("Set-Txn"));
    }

    [Fact]
    public async Task PostEndpointApp_HostAllocatedOpaqueId_CreatesTheAppUnderThatId()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithEndpointIdsAsync(StandaloneEndpointId, cancellationToken);

        // Act
        using var created = await SendAsync(HttpMethod.Post, "EndpointApps", ControlsEndpointApp(), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(
            StandaloneEndpointId,
            (await ReadAsync(created, cancellationToken))
            .GetProperty("id")
            .GetString());
    }

    [Fact]
    public async Task GetEndpointApp_HostAllocatedOpaqueId_IsReadableAtItsEscapedRoute()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithEndpointIdsAsync(StandaloneEndpointId, cancellationToken);
        await CreateControlsEndpointAppAsync(cancellationToken);

        // Act
        using var get = await SendAsync(HttpMethod.Get, StandaloneEndpointRoute(), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
    }

    [Fact]
    public async Task PostEndpointApp_HostAllocatesTheIdOfAnExistingApp_Returns409()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithEndpointIdsAsync(StandaloneEndpointId, cancellationToken);
        await CreateControlsEndpointAppAsync(cancellationToken);

        // Act
        using var duplicate = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            ControlsEndpointApp(),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task PostEndpointApp_HostAllocatesTheIdOfADeletedApp_Returns409()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithEndpointIdsAsync(StandaloneEndpointId, cancellationToken);
        await CreateControlsEndpointAppAsync(cancellationToken);
        using var delete = await SendAsync(HttpMethod.Delete, StandaloneEndpointRoute(), cancellationToken);
        RequireOutcome(HttpStatusCode.NoContent, delete.StatusCode);

        // Act
        using var recycled = await SendAsync(HttpMethod.Post, "EndpointApps", ControlsEndpointApp(), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, recycled.StatusCode);
    }

    [Fact]
    public async Task PostEndpointApp_HostAllocatesTheIdOfAPendingCreate_Returns409()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithEndpointIdsAsync(PendingEndpointId, cancellationToken);
        await AcceptPendingEndpointAppAsync(cancellationToken);

        // Act
        using var reserved = await SendAsync(HttpMethod.Post, "EndpointApps", ControlsEndpointApp(), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, reserved.StatusCode);
    }

    [Fact]
    public async Task GetAsyncResult_PendingCreateAfterTheIdPolicyChanged_CompletesUnderItsReservedId()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var recorder = await RestartWithEndpointIdsAsync(PendingEndpointId, cancellationToken);
        var txn = await AcceptPendingEndpointAppAsync(cancellationToken);
        var callsBeforeRestart = recorder.Calls;
        await RestartWithIdsAsync(
            () => ScimResourceIdAllocator.FromUuids((_, _, _) => Guid.CreateVersion7(s_uuidVersion7Time)),
            cancellationToken);

        _authority.CanRun = true;

        // Act
        var token = await ResultAsync("AsyncResults/" + txn, cancellationToken);

        // Assert
        var completion = (await ScimSetCodec.VerifyAsync(token, Authority.Issuer, Authority.Audience, _authority.Key))
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        Assert.Equal(
            "201",
            completion
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            PendingEndpointId,
            completion
                .GetProperty("response")
                .GetProperty("id")
                .GetString());

        Assert.Equal(callsBeforeRestart, recorder.Calls);
    }

    [Fact]
    public async Task PostEndpointApp_UuidPolicyAfterTheChange_CreatesTheAppUnderAVersion7Id()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithEndpointIdsAsync(PendingEndpointId, cancellationToken);
        await AcceptPendingEndpointAppAsync(cancellationToken);
        await RestartWithIdsAsync(
            () => ScimResourceIdAllocator.FromUuids((_, _, _) => Guid.CreateVersion7(s_uuidVersion7Time)),
            cancellationToken);

        // Act
        using var fresh = await SendAsync(HttpMethod.Post, "EndpointApps", ControlsEndpointApp(), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, fresh.StatusCode);
        Assert.Equal(
            7,
            Guid.Parse(
                    Assert.IsType<string>(
                        (await ReadAsync(fresh, cancellationToken))
                        .GetProperty("id")
                        .GetString(),
                        exactMatch: false))
                .Version);
    }

    [Fact]
    public async Task PostEndpointApp_HostAllocation_IsCalledWithTheEndpointAppInventoryScope()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var recorder = await RestartWithEndpointIdsAsync(StandaloneEndpointId, cancellationToken);

        // Act
        using var created = await SendAsync(HttpMethod.Post, "EndpointApps", ControlsEndpointApp(), cancellationToken);

        // Assert
        Assert.NotEmpty(recorder.Scopes);
        Assert.All(recorder.Scopes, scope => Assert.Equal(("tenant", "source", "EndpointApp"), scope));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public async Task PostBulk_ReciprocalManagersWithHostIds_CreatesEachUserUnderItsOpaqueIdWithTheOtherAsManager(
        bool deferred,
        int index
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithManagedIdsAsync(cancellationToken);

        // Act
        var operations = await SubmitReciprocalManagedBulkAsync(deferred, cancellationToken);

        // Assert
        var operation = operations[index];
        Assert.Equal("201", PartStatus(operation));
        var user = operation.GetProperty("response");
        Assert.Equal(
            ManagedId(index + 1),
            user
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            ManagedId(2 - index),
            user
                .GetProperty(ScimIdentitySchemas.EnterpriseUser.Id)
                .GetProperty("manager")
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostMe_AfterAReciprocalBulkWithHostIds_CreatesTheSubjectUnderTheNextOpaqueId(
        bool deferred
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var recorder = await RestartWithManagedIdsAsync(cancellationToken);
        await SubmitReciprocalManagedBulkAsync(deferred, cancellationToken);
        _authority.AliasKey = "subject";

        // Act
        var status = await PostManagedMeAsync(deferred, cancellationToken);

        // Assert
        Assert.Equal("201", status);
        Assert.Equal(3, recorder.Calls);
        using var read = await SendAsync(
            HttpMethod.Get,
            "Users/" + Uri.EscapeDataString(ManagedId(3)),
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostBulk_ReciprocalManagersWithHostIds_CallsTheAllocatorWithTheUserInventoryScope(
        bool deferred
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var recorder = await RestartWithManagedIdsAsync(cancellationToken);

        // Act
        await SubmitReciprocalManagedBulkAsync(deferred, cancellationToken);

        // Assert
        Assert.Equal(2, recorder.Calls);
        Assert.All(recorder.Scopes, scope => Assert.Equal(("tenant", "source", "User"), scope));
    }

    [Fact]
    public async Task PostBulk_CreateDeniedForTheActor_RejectsThePart()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithIdsAsync(
            () => new ScimResourceIdAllocator(new IdAllocationRecorder(_ => "unexpected").Allocate),
            cancellationToken);

        // Act
        using var rejected = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(UnapprovedBulk)
            {
                Async = true,
                Actor = "denied-create",
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        Assert.True(PartStatus(BulkParts(await ReadAsync(rejected, cancellationToken))[0]) is "403" or "404");
    }

    [Fact]
    public async Task PostBulk_CreateDeniedForTheActor_DoesNotCallTheHostAllocator()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var recorder = new IdAllocationRecorder(_ => "unexpected");
        await RestartWithIdsAsync(() => new ScimResourceIdAllocator(recorder.Allocate), cancellationToken);

        // Act
        using var rejected = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(UnapprovedBulk)
            {
                Async = true,
                Actor = "denied-create",
            },
            cancellationToken);

        // Assert
        Assert.Equal(0, recorder.Calls);
    }

    private static string SharedIdUser(
        string actor
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimIdentitySchemas.User.Id },
            userName = actor,
            externalId = "shared-client-id",
        });

    private static string StandaloneEndpointRoute() => "EndpointApps/" + Uri.EscapeDataString(StandaloneEndpointId);

    private static string ManagedId(
        int call
    ) => "managed % id " + call.ToString(CultureInfo.InvariantCulture);

    private async Task RestartWithIdsAsync(
        Func<ScimResourceIdAllocator> ids,
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(new AsyncHostOptions { Ids = ids }, cancellationToken);
    }

    private async Task CreateSharedIdUserAsync(
        string actor,
        CancellationToken cancellationToken
    )
    {
        using var absent = await SendAsync(
            HttpMethod.Get,
            "Users/" + SharedId,
            new AsyncSend { Actor = actor },
            cancellationToken);

        RequireOutcome(HttpStatusCode.NotFound, absent.StatusCode);
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(SharedIdUser(actor)) { Actor = actor },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
    }

    private async Task CreateSharedIdUsersInThreeInventoriesAsync(
        CancellationToken cancellationToken
    )
    {
        await RestartWithIdsAsync(() => new ScimResourceIdAllocator((_, _, _) => SharedId), cancellationToken);
        foreach (var actor in new[] { "original", "other-tenant", "other-source" })
        {
            await CreateSharedIdUserAsync(actor, cancellationToken);
        }
    }

    /// <summary>
    /// Creates and deletes a user under a fixed id, then restarts with an allocator that issues the same id.
    /// </summary>
    private async Task ReserveIdThroughADeletedUserAsync(
        CancellationToken cancellationToken
    )
    {
        await RestartWithIdsAsync(() => new ScimResourceIdAllocator((_, _, _) => IssuedOnceId), cancellationToken);
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"first"}""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var deleted = await SendAsync(HttpMethod.Delete, "Users/" + IssuedOnceId, cancellationToken);
        RequireOutcome(HttpStatusCode.NoContent, deleted.StatusCode);
        await RestartWithIdsAsync(() => new ScimResourceIdAllocator((_, _, _) => IssuedOnceId), cancellationToken);
    }

    private async Task<IdAllocationRecorder> RestartWithEndpointIdsAsync(
        string candidate,
        CancellationToken cancellationToken
    )
    {
        var recorder = new IdAllocationRecorder(_ => candidate);
        await RestartWithIdsAsync(
            () => new ScimResourceIdAllocator(recorder.Allocate, (_, _) => true),
            cancellationToken);

        _authority.AgreedRetrieval = true;

        return recorder;
    }

    private async Task CreateControlsEndpointAppAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(HttpMethod.Post, "EndpointApps", ControlsEndpointApp(), cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
    }

    private async Task<string> AcceptPendingEndpointAppAsync(
        CancellationToken cancellationToken
    )
    {
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            new AsyncSend(ControlsEndpointApp()) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, accepted.StatusCode);

        return accepted
            .Headers
            .GetValues("Set-Txn")
            .Single();
    }

    private async Task<IdAllocationRecorder> RestartWithManagedIdsAsync(
        CancellationToken cancellationToken
    )
    {
        var recorder = new IdAllocationRecorder(ManagedId);
        await RestartWithIdsAsync(() => new ScimResourceIdAllocator(recorder.Allocate), cancellationToken);
        _authority.CanRun = true;

        return recorder;
    }

    /// <summary>
    /// Posts the reciprocal manager bulk and returns its two parts, read from the response or, for a deferred bulk,
    /// from the signed part completions.
    /// </summary>
    private async Task<JsonElement[]> SubmitReciprocalManagedBulkAsync(
        bool deferred,
        CancellationToken cancellationToken
    )
    {
        using var bulk = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(ReciprocalManagedBulk) { Async = deferred },
            cancellationToken);

        if (!deferred)
        {
            return BulkParts(await ReadAsync(bulk, cancellationToken));
        }

        var directory = bulk
            .Headers
            .GetValues("Set-Txn")
            .Single();

        var operations = new JsonElement[2];
        for (var i = 0; i < operations.Length; i++)
        {
            var signed = await ResultAsync(
                "AsyncResults/" + directory + "/" + i.ToString(CultureInfo.InvariantCulture),
                cancellationToken);

            operations[i] = (await ScimSetCodec.VerifyAsync(
                    signed,
                    Authority.Issuer,
                    Authority.Audience,
                    _authority.Key))
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse);
        }

        return operations;
    }

    private async Task<string?> PostManagedMeAsync(
        bool deferred,
        CancellationToken cancellationToken
    )
    {
        using var me = await SendAsync(
            HttpMethod.Post,
            "Me",
            new AsyncSend(
                """{"schemas":""" + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"subject"}""")
            {
                Async = deferred,
            },
            cancellationToken);

        if (!deferred)
        {
            return ((int)me.StatusCode).ToString(CultureInfo.InvariantCulture);
        }

        var signed = await ResultAsync(
            "AsyncResults/"
            + me
                .Headers
                .GetValues("Set-Txn")
                .Single(),
            cancellationToken);

        return (await ScimSetCodec.VerifyAsync(signed, Authority.Issuer, Authority.Audience, _authority.Key))
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse)
            .GetProperty("status")
            .GetString();
    }

    /// <summary>Host id allocator double that numbers its calls and records the inventory scope of each call.</summary>
    private sealed class IdAllocationRecorder
    {
        private readonly Func<int, string> _next;
        private int _calls;

        internal IdAllocationRecorder(
            Func<int, string> next
        )
        {
            _next = next;
        }

        internal ConcurrentQueue<(string Tenant, string Source, string Type)> Scopes { get; } = new();

        internal int Calls => Volatile.Read(ref _calls);

        internal string Allocate(
            string tenant,
            string source,
            string type
        )
        {
            Scopes.Enqueue((tenant, source, type));

            return _next(Interlocked.Increment(ref _calls));
        }
    }
}
