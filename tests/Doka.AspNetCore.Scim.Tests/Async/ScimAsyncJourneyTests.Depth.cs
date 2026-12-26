using Doka.Scim.Protocol.Async;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string SelectorUser = """{"schemas":"""
        + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"test","displayName":"before","emails":["""
        + """{"type":"work","value":"before"}]}""";

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void MaximumJsonDepth_NonPositiveValue_ThrowsArgumentOutOfRange(
        int depth
    )
    {
        // Arrange
        ScimRequestBodyOptions Configure() => new() { MaximumJsonDepth = depth };

        // Act
        var exception = Record.Exception(Configure);

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(exception);
    }

    [Fact]
    public void MaximumJsonDepth_NotConfigured_Is64()
    {
        // Arrange
        var options = new ScimRequestBodyOptions();

        // Act
        var depth = options.MaximumJsonDepth;

        // Assert
        Assert.Equal(64, depth);
    }

    [Theory]
    [InlineData(63)]
    [InlineData(64)]
    public async Task PostUser_UnknownPropertyContainersWithinTheDefaultDepth_CreatesTheUser(
        int depth
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var body = CreateDeepUser(depth);

        // Act
        using var response = await SendAsync(HttpMethod.Post, "Users", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task PostUser_UnknownPropertyContainersBeyondTheDefaultDepth_IsRejected()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var body = CreateDeepUser(65);

        // Act
        using var response = await SendAsync(HttpMethod.Post, "Users", body, cancellationToken);

        // Assert
        await AssertDepthRejectionAsync(response, cancellationToken);
    }

    [Theory]
    [InlineData(false, 80, 201, 1)]
    [InlineData(true, 77, 201, 1)]
    public async Task AsyncExecution_HostRestartedWithASmallerDepth_UsesTheAcceptedWireDepth(
        bool bulk,
        int inputDepth,
        int expectedCompletion,
        int users
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithDepthAsync(80, cancellationToken);

        // WHY: User contributes one container, the enclosing bulk request contributes three more.
        var body = CreateDeepUser(inputDepth);
        var route = bulk
            ? "Bulk"
            : "Users";

        if (bulk)
        {
            body = BulkUser(body);
        }

        using var accepted = await SendAsync(
            HttpMethod.Post,
            route,
            new AsyncSend(body) { Async = true },
            cancellationToken);

        var transaction = accepted
            .Headers
            .GetValues("Set-Txn")
            .Single();

        // Act
        // WHY: The sequence accept, restart with a smaller limit, execute is the contract: execution after the restart
        // must keep the depth the request was accepted under.
        _authority.CanRun = true;
        await RestartWithDepthAsync(3, cancellationToken);
        var token = await ResultAsync(
            "AsyncResults/"
            + transaction
            + (bulk
                ? "/0"
                : ""),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var claims = ScimSetCodec.Verify(token, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            expectedCompletion.ToString(CultureInfo.InvariantCulture),
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());

        await using var check = App.Services.CreateAsyncScope();
        var context = check.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            users,
            await context
                .Set<ScimUser>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            1,
            await context
                .Set<ScimAsyncOperation>()
                .CountAsync(cancellationToken));
    }

    [Fact]
    public async Task PostUser_AsyncRequestBeyondTheConfiguredDepth_IsRejectedWithoutQueuing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithDepthAsync(3, cancellationToken);

        // Act
        using var rejected = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(CreateDeepUser(4)) { Async = true },
            cancellationToken);

        // Assert
        await AssertDepthRejectionAsync(rejected, cancellationToken);
        await using var check = App.Services.CreateAsyncScope();
        Assert.False(
            await check
                .ServiceProvider
                .GetRequiredService<Host>()
                .Set<ScimAsyncOperation>()
                .AnyAsync(cancellationToken));
    }

    [Theory]
    [InlineData(9)]
    [InlineData(80)]
    public async Task PatchUser_AtTheConfiguredDepth_Succeeds(
        int maximum
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var route = await CreateUserAtDepthAsync(maximum, cancellationToken);

        // Act
        using var patched = await SendAsync(HttpMethod.Patch, route, DeepPatch(maximum), cancellationToken);

        // Assert
        Assert.True(patched.IsSuccessStatusCode);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(80)]
    public async Task PatchUser_BeyondTheConfiguredDepth_IsRejected(
        int maximum
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var route = await CreateUserAtDepthAsync(maximum, cancellationToken);

        // Act
        using var tooDeepPatch = await SendAsync(HttpMethod.Patch, route, DeepPatch(maximum + 1), cancellationToken);

        // Assert
        await AssertDepthRejectionAsync(tooDeepPatch, cancellationToken);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(80)]
    public async Task PostBulk_WholeRequestAtTheConfiguredDepth_CreatesTheUser(
        int maximum
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUserAtDepthAsync(maximum, cancellationToken);
        var body = BulkUser(CreateDeepUser(maximum - 3));

        // Act
        using var acceptedBulk = await SendAsync(HttpMethod.Post, "Bulk", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, acceptedBulk.StatusCode);
        using var bulk = JsonDocument.Parse(await acceptedBulk.Content.ReadAsByteArrayAsync(cancellationToken));

        Assert.Equal(
            "201",
            bulk
                .RootElement
                .GetProperty("Operations")[0]
                .GetProperty("status")
                .GetString());

        await using var check = App.Services.CreateAsyncScope();
        Assert.Equal(
            2,
            await check
                .ServiceProvider
                .GetRequiredService<Host>()
                .Set<ScimUser>()
                .CountAsync(cancellationToken));
    }

    [Theory]
    [InlineData(9)]
    [InlineData(80)]
    public async Task PostBulk_WholeAsyncRequestBeyondTheConfiguredDepth_IsRejectedWithoutQueuing(
        int maximum
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUserAtDepthAsync(maximum, cancellationToken);
        var body = BulkUser(CreateDeepUser(maximum - 2));

        // Act
        using var rejectedBulk = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(body) { Async = true },
            cancellationToken);

        // Assert
        await AssertDepthRejectionAsync(rejectedBulk, cancellationToken);
        await using var check = App.Services.CreateAsyncScope();
        var context = check.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            1,
            await context
                .Set<ScimUser>()
                .CountAsync(cancellationToken));

        Assert.False(
            await context
                .Set<ScimAsyncOperation>()
                .AnyAsync(cancellationToken));
    }

    [Fact]
    public void MaximumPatchOperations_NotConfigured_Is100()
    {
        // Arrange
        var options = new ScimRequestBodyOptions();

        // Act
        var maximum = options.MaximumPatchOperations;

        // Assert
        Assert.Equal(100, maximum);
    }

    [Fact]
    public void MaximumPatchOperations_Zero_ThrowsArgumentOutOfRange()
    {
        // Arrange
        ScimRequestBodyOptions Configure() => new() { MaximumPatchOperations = 0 };

        // Act
        var exception = Record.Exception(Configure);

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(exception);
    }

    [Theory]
    [InlineData(false, HttpStatusCode.BadRequest)]
    [InlineData(true, HttpStatusCode.OK)]
    public async Task Patch_MoreOperationsThanTheConfiguredCount_IsRejectedWith400(
        bool bulk,
        HttpStatusCode response
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithPatchCountAsync(101, cancellationToken);
        var route = await CreatePatchTargetAsync(CreateDeepUser(2), cancellationToken);
        var body = PatchCountBody(route, 102, bulk);

        // Act
        using var rejected = await SendPatchAsync(route, body, bulk, false, cancellationToken);

        // Assert
        Assert.Equal(response, rejected.StatusCode);
        Assert.Equal("400", await PatchOutcomeAsync(rejected, bulk, cancellationToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Patch_OperationsAtTheConfiguredCount_AppliesThePatch(
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithPatchCountAsync(101, cancellationToken);
        var route = await CreatePatchTargetAsync(CreateDeepUser(2), cancellationToken);
        var body = PatchCountBody(route, 101, bulk);

        // Act
        using var accepted = await SendPatchAsync(route, body, bulk, false, cancellationToken);

        // Assert
        Assert.True(accepted.IsSuccessStatusCode);
        Assert.Equal("updated", (await ReadPatchTargetAsync(route, cancellationToken)).DisplayName);
    }

    // WHY: For deferred writes the sequence accept, restart with a limit of one, execute is the contract: the execution
    // keeps the operation count the request was accepted under.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Patch_DeferredOperationsAtTheConfiguredCount_ApplyAfterARestartWithALowerCount(
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithPatchCountAsync(101, cancellationToken);
        var route = await CreatePatchTargetAsync(CreateDeepUser(2), cancellationToken);
        var body = PatchCountBody(route, 101, bulk);

        // Act
        using var accepted = await SendPatchAsync(route, body, bulk, true, cancellationToken);
        _authority.CanRun = true;
        await RestartWithPatchCountAsync(1, cancellationToken);
        var status = await CompletionStatusAsync(accepted, bulk, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.True(status is "200" or "204", status);
        Assert.Equal("updated", (await ReadPatchTargetAsync(route, cancellationToken)).DisplayName);
    }

    [Theory]
    [InlineData(false, HttpStatusCode.BadRequest)]
    [InlineData(true, HttpStatusCode.OK)]
    public async Task Patch_SelectorBeyondTheConditionLimit_IsRejectedWith400AndKeepsTheResource(
        bool bulk,
        HttpStatusCode response
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithSelectorConditionsAsync(101, cancellationToken);
        var route = await CreatePatchTargetAsync(SelectorUser, cancellationToken);
        var body = SelectorPatchBody(route, 102, bulk);

        // Act
        using var rejected = await SendPatchAsync(route, body, bulk, false, cancellationToken);

        // Assert
        Assert.Equal(response, rejected.StatusCode);
        Assert.Equal("400", await PatchOutcomeAsync(rejected, bulk, cancellationToken));
        Assert.Equal(("before", "before"), await ReadPatchTargetAsync(route, cancellationToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Patch_SelectorWithinTheConditionLimit_AppliesThePatch(
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithSelectorConditionsAsync(101, cancellationToken);
        var route = await CreatePatchTargetAsync(SelectorUser, cancellationToken);
        var body = SelectorPatchBody(route, 101, bulk);

        // Act
        using var accepted = await SendPatchAsync(route, body, bulk, false, cancellationToken);

        // Assert
        Assert.True(accepted.IsSuccessStatusCode);
        Assert.Equal(("after", "after"), await ReadPatchTargetAsync(route, cancellationToken));
    }

    // WHY: For deferred writes the sequence accept, restart with a limit of one, execute is the contract: the execution
    // keeps the condition limit the request was accepted under.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Patch_DeferredSelectorWithinTheConditionLimit_AppliesAfterARestartWithALowerLimit(
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithSelectorConditionsAsync(101, cancellationToken);
        var route = await CreatePatchTargetAsync(SelectorUser, cancellationToken);
        var body = SelectorPatchBody(route, 101, bulk);

        // Act
        using var accepted = await SendPatchAsync(route, body, bulk, true, cancellationToken);
        _authority.CanRun = true;
        await RestartWithSelectorConditionsAsync(1, cancellationToken);
        var status = await CompletionStatusAsync(accepted, bulk, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.True(status is "200" or "204", status);
        Assert.Equal(("after", "after"), await ReadPatchTargetAsync(route, cancellationToken));
    }

    [Fact]
    public async Task Patch_DeferredSelector_StoresTheAcceptedConditionLimitWithTheRequest()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithSelectorConditionsAsync(101, cancellationToken);
        var route = await CreatePatchTargetAsync(SelectorUser, cancellationToken);
        using var accepted = await SendPatchAsync(
            route,
            SelectorPatchBody(route, 101, false),
            false,
            true,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, accepted.StatusCode);

        // Act
        var stored = await ReadAcceptedRequestAsync(
            accepted
                .Headers
                .GetValues("Set-Txn")
                .Single(),
            cancellationToken);

        // Assert
        Assert.Equal(101, (int?)stored["PatchPathLimits"]?["MaximumConditions"]);
    }

    private async Task<string> CreateUserAtDepthAsync(
        int maximum,
        CancellationToken cancellationToken
    )
    {
        await RestartWithDepthAsync(maximum, cancellationToken);

        return await CreatePatchTargetAsync(CreateDeepUser(maximum), cancellationToken);
    }

    private async Task<string> CreatePatchTargetAsync(
        string body,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(HttpMethod.Post, "Users", body, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);

        return "Users/"
            + Assert
                .IsType<Uri>(created.Headers.Location, exactMatch: false)
                .Segments
                .Last();
    }

    private static string DeepPatch(
        int depth
    ) => """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"replace","path":"displayName","value":"updated","unknown":"""
        + Containers(depth - 3)
        + "}]}";

    private static string PatchCountBody(
        string route,
        int count,
        bool bulk
    )
    {
        var operation = new
        {
            op = "replace",
            path = "displayName",
            value = "updated",
        };

        return PatchBody(route, Enumerable.Repeat(operation, count), bulk);
    }

    private static string SelectorPatchBody(
        string route,
        int predicates,
        bool bulk
    )
    {
        var selector = "emails[" + string.Join(" or ", Enumerable.Repeat("type eq \"work\"", predicates)) + "].value";

        var operations = new[]
        {
            new
            {
                op = "replace",
                path = "displayName",
                value = "after",
            },
            new
            {
                op = "replace",
                path = selector,
                value = "intermediate",
            },
            new
            {
                op = "replace",
                path = selector,
                value = "after",
            },
        };

        return PatchBody(route, operations, bulk);
    }

    private static string PatchBody<TOperation>(
        string route,
        IEnumerable<TOperation> operations,
        bool bulk
    )
    {
        var patch = new
        {
            schemas = new[] { "urn:ietf:params:scim:api:messages:2.0:PatchOp" },
            Operations = operations,
        };

        if (!bulk)
        {
            return JsonSerializer.Serialize(patch);
        }

        var part = new
        {
            method = "PATCH",
            path = "/" + route,
            data = patch,
        };

        var envelope = new
        {
            schemas = new[] { "urn:ietf:params:scim:api:messages:2.0:BulkRequest" },
            Operations = new[] { part },
        };

        return JsonSerializer.Serialize(envelope);
    }

    private Task<HttpResponseMessage> SendPatchAsync(
        string route,
        string body,
        bool bulk,
        bool queue,
        CancellationToken cancellationToken
    ) => bulk
        ? SendAsync(HttpMethod.Post, "Bulk", new AsyncSend(body) { Async = queue }, cancellationToken)
        : SendAsync(HttpMethod.Patch, route, new AsyncSend(body) { Async = queue }, cancellationToken);

    private async Task<string?> CompletionStatusAsync(
        HttpResponseMessage accepted,
        bool bulk,
        CancellationToken cancellationToken
    )
    {
        var result = await ResultAsync(
            "AsyncResults/"
            + accepted
                .Headers
                .GetValues("Set-Txn")
                .Single()
            + (bulk
                ? "/0"
                : ""),
            cancellationToken);

        var claims = ScimSetCodec.Verify(result, Authority.Issuer, Authority.Audience, _authority.Key);

        return claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse)
            .GetProperty("status")
            .GetString();
    }

    private async Task<(string? DisplayName, string? Email)> ReadPatchTargetAsync(
        string route,
        CancellationToken cancellationToken
    )
    {
        using var current = await SendAsync(HttpMethod.Get, route, cancellationToken);
        var user = await ReadAsync(current, cancellationToken);
        var email = user.TryGetProperty("emails", out var emails)
            ? emails[0]
                .GetProperty("value")
                .GetString()
            : null;

        return (user
            .GetProperty("displayName")
            .GetString(), email);
    }

    private async Task RestartWithPatchCountAsync(
        int limit,
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder
                    => builder.Services.AddSingleton(new ScimRequestBodyOptions { MaximumPatchOperations = limit }),
            },
            cancellationToken);
    }

    private async Task RestartWithSelectorConditionsAsync(
        int conditions,
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder => builder.Services.AddSingleton(
                    new ScimRequestBodyOptions
                    {
                        PatchPathLimits = new ScimFilterLimits(maximumConditions: conditions),
                    }),
            },
            cancellationToken);
    }

    private async Task<JsonObject> ReadAcceptedRequestAsync(
        string transaction,
        CancellationToken cancellationToken
    )
    {
        await using var di = App.Services.CreateAsyncScope();
        var sealedRequest = await StoredOperation(di, transaction)
            .Select(item => EF.Property<byte[]>(item, "Request"))
            .SingleAsync(cancellationToken);

        var protector = _keys.CreateProtector(
            "Doka.Scim.Async.v1",
            "tenant",
            "source",
            "original",
            transaction,
            "request");

        return JsonNode
                .Parse(protector.Unprotect(sealedRequest))
                ?.AsObject()
            ?? throw new InvalidOperationException("The accepted request is empty.");
    }

    /// <summary>Returns the status of a direct patch, or of the only part of a bulk patch.</summary>
    private static async Task<string?> PatchOutcomeAsync(
        HttpResponseMessage response,
        bool bulk,
        CancellationToken cancellationToken
    )
    {
        if (!bulk)
        {
            return ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
        }

        using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));

        return document
            .RootElement
            .GetProperty("Operations")[0]
            .GetProperty("status")
            .GetString();
    }

    private async Task RestartWithDepthAsync(
        int depth,
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(new AsyncHostOptions { MaximumJsonDepth = depth }, cancellationToken);
    }

    private static string CreateDeepUser(
        int depth
    ) => """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"""
        + JsonSerializer.Serialize(
            Guid
                .NewGuid()
                .ToString("N"))
        + ""","ignored":"""
        + Containers(depth - 1)
        + "}";

    private static string BulkUser(
        string body
    ) => """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":["""
        + """{"method":"POST","path":"/Users","bulkId":"one","data":"""
        + body
        + "}]}";

    private static string Containers(
        int depth
    )
    {
        var value = "[]";
        for (var index = 1; index < depth; index++)
        {
            value = index % 2 == 0
                ? "[" + value + "]"
                : "{\"next\":" + value + "}";
        }

        return value;
    }

    private static async Task AssertDepthRejectionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var error = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.Equal(
            "JSON nesting exceeds the configured limit.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.False(response.Headers.Contains("Set-Txn"));
    }
}
