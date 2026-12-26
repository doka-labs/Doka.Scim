using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>Continues cursors after the host changed the rights of the caller.</summary>
public sealed class ScimCursorRightsExpansionTests
{
    private const string Request = """{"count":1,"sortBy":"userName"}""";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_NextCursorAfterAConfirmedExpansion_ContinuesBehindItsPosition(
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartAsync(policy, cancellationToken);
        var (_, second) = await WalkAsync(host, policy, post, cancellationToken);
        policy.SearchGrant = Grant("rights-2", null, "rights-1");

        // Act
        var (status, page) = await ContinueAsync(host, post, ScimCursorRequests.Next(second), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["dave"], ScimCursorRequests.Values(page));
        Assert.Equal(4, ScimCursorRequests.Total(page));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_PreviousCursorAfterAConfirmedExpansion_ReturnsThePageBeforeItsPosition(
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartAsync(policy, cancellationToken);
        var (_, second) = await WalkAsync(host, policy, post, cancellationToken);
        policy.SearchGrant = Grant("rights-2", null, "rights-1");

        // Act
        var (status, page) = await ContinueAsync(host, post, ScimCursorRequests.Previous(second), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["bob"], ScimCursorRequests.Values(page));
    }

    [Theory]
    [InlineData("rights-0", false, false)]
    [InlineData("rights-0", true, false)]
    [InlineData("rights-0", false, true)]
    [InlineData(null, false, false)]
    [InlineData(null, true, false)]
    [InlineData(null, true, true)]
    public async Task Search_CursorOfARevisionTheHostDoesNotConfirm_Returns400InvalidCursor(
        string? confirmed,
        bool post,
        bool backward
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartAsync(policy, cancellationToken);
        var (_, second) = await WalkAsync(host, policy, post, cancellationToken);
        policy.SearchGrant = confirmed is null
            ? Grant("rights-2", null)
            : Grant("rights-2", null, confirmed);

        // Act
        var answer = await ContinueAsync(
            host,
            post,
            backward
                ? ScimCursorRequests.Previous(second)
                : ScimCursorRequests.Next(second),
            cancellationToken);

        // Assert
        ScimCursorRequests.AssertError(answer, HttpStatusCode.BadRequest, "invalidCursor");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_CursorAfterAMixedRightsChange_Returns400InvalidCursor(
        bool backward
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartAsync(policy, cancellationToken);
        var (ids, second) = await WalkAsync(host, policy, false, cancellationToken);
        policy.SearchGrant = Grant("rights-2", [ids["alice"], ids["carol"], ids["dave"]]);

        // Act
        var answer = await ContinueAsync(
            host,
            false,
            backward
                ? ScimCursorRequests.Previous(second)
                : ScimCursorRequests.Next(second),
            cancellationToken);

        // Assert
        ScimCursorRequests.AssertError(answer, HttpStatusCode.BadRequest, "invalidCursor");
    }

    [Fact]
    public async Task Search_RepeatedExpansionsOnTwoInstances_ContinueOnBoth()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var ring = new ScimTestKeyRing();
        var policy = new ScimProviderTestPolicy { ConfigureServices = ring.Configure };
        await using var host = await StartAsync(policy, cancellationToken);
        var (_, second) = await WalkAsync(host, policy, false, cancellationToken);
        var otherPolicy = new ScimProviderTestPolicy
        {
            ConfigureServices = ring.Configure,
            SharedDatabase = host.Database,
        };

        await using var other = await ScimCursorRequests.StartAsync(otherPolicy, cancellationToken);
        policy.SearchGrant = Grant("rights-2", null, "rights-1");
        await ContinueAsync(host, false, ScimCursorRequests.Next(second), cancellationToken);
        policy.SearchGrant = Grant("rights-3", null, "rights-1", "rights-2");
        otherPolicy.SearchGrant = policy.SearchGrant;

        // Act
        var answers = await Task.WhenAll(
            ContinueAsync(host, false, ScimCursorRequests.Next(second), cancellationToken),
            ContinueAsync(other, false, ScimCursorRequests.Next(second), cancellationToken));

        // Assert
        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.OK, answer.Status));
        Assert.All(answers, answer => Assert.Equal(["dave"], ScimCursorRequests.Values(answer.Body)));
    }

    [Fact]
    public async Task Search_CursorEndedByAWithdrawalOnAnotherInstance_StaysInvalidAfterALaterExpansion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var ring = new ScimTestKeyRing();
        var policy = new ScimProviderTestPolicy { ConfigureServices = ring.Configure };
        await using var host = await StartAsync(policy, cancellationToken);
        var (ids, second) = await WalkAsync(host, policy, false, cancellationToken);
        await using (var other = await ScimCursorRequests.StartAsync(
            new ScimProviderTestPolicy
            {
                ConfigureServices = ring.Configure,
                SharedDatabase = host.Database,
                SearchGrant = Grant("rights-2", [ids["dave"]]),
            },
            cancellationToken))
        {
            await ScimCursorRequests.PageAsync(other, false, ScimCursorRequests.Json(Request), cancellationToken);
        }

        policy.SearchGrant = Grant("rights-3", null, "rights-1", "rights-2");

        // Act
        var answer = await ContinueAsync(host, false, ScimCursorRequests.Next(second), cancellationToken);

        // Assert
        ScimCursorRequests.AssertError(answer, HttpStatusCode.BadRequest, "invalidCursor");
    }

    [Fact]
    public async Task Search_CursorInvalidatedOnARestartedInstance_IsInvalidOnTheFirst()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var ring = new ScimTestKeyRing();
        var policy = new ScimProviderTestPolicy { ConfigureServices = ring.Configure };
        await using var host = await StartAsync(policy, cancellationToken);
        var (_, second) = await WalkAsync(host, policy, false, cancellationToken);
        await using (var restarted = await ScimCursorRequests.StartAsync(
            new ScimProviderTestPolicy
            {
                ConfigureServices = ring.Configure,
                SharedDatabase = host.Database,
            },
            cancellationToken))
        {
            await using var scope = restarted.Services.CreateAsyncScope();
            await scope
                .ServiceProvider
                .GetRequiredService<IScimCursorAuthorization>()
                .InvalidateAsync(
                    new ScimProvisioningScope(
                        ScimProviderTestPolicy.TenantId,
                        ScimProviderTestPolicy.SourceId,
                        "client"),
                    cancellationToken);
        }

        // Act
        var answer = await ContinueAsync(host, false, ScimCursorRequests.Next(second), cancellationToken);

        // Assert
        ScimCursorRequests.AssertError(answer, HttpStatusCode.BadRequest, "invalidCursor");
    }

    private static Task<ScimProviderTestHost> StartAsync(
        ScimProviderTestPolicy policy,
        CancellationToken cancellationToken
    ) => ScimCursorRequests.StartAsync(policy, cancellationToken, "alice", "bob", "carol", "dave");

    /// <summary>Hides alice under the first revision and returns the ids and the second page of the walk.</summary>
    private static async Task<(Dictionary<string, string> Ids, JsonElement Second)> WalkAsync(
        ScimProviderTestHost host,
        ScimProviderTestPolicy policy,
        bool post,
        CancellationToken cancellationToken
    )
    {
        var all = await host.ReadAsync(HttpMethod.Get, "/Users?startIndex=1", HttpStatusCode.OK, cancellationToken);
        var ids = all
            .GetProperty("Resources")
            .EnumerateArray()
            .ToDictionary(
                user => ScimCursorRequests.Text(user, "userName") ?? "",
                user => ScimCursorRequests.Text(user, "id") ?? "",
                StringComparer.Ordinal);

        policy.SearchGrant = Grant("rights-1", [ids["bob"], ids["carol"], ids["dave"]]);
        var first = await ScimCursorRequests.PageAsync(host, post, ScimCursorRequests.Json(Request), cancellationToken);

        var second = await ScimCursorRequests.PageAsync(
            host,
            post,
            ScimCursorRequests.With(ScimCursorRequests.Json(Request), ScimCursorRequests.Next(first)),
            cancellationToken);

        return (ids, second);
    }

    private static Task<(HttpStatusCode Status, JsonElement Body)> ContinueAsync(
        ScimProviderTestHost host,
        bool post,
        string cursor,
        CancellationToken cancellationToken
    ) => ScimCursorRequests.SearchAsync(
        host,
        post,
        ScimCursorRequests.With(ScimCursorRequests.Json(Request), cursor),
        cancellationToken);

    private static ScimSearchGrant Grant(
        string revision,
        string[]? allowedIds,
        params string[] expandedFrom
    ) => new(allowedIds, revision)
    {
        CanContinuePriorRevision = expandedFrom.Length == 0
            ? null
            : prior => expandedFrom.Contains(prior, StringComparer.Ordinal),
    };
}
