using System.Threading.Channels;
using Doka.AspNetCore.Scim.Async;
using Doka.AspNetCore.Scim.Bulk;
using Doka.AspNetCore.Scim.Events;
using Doka.AspNetCore.Scim.Search;
using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string AuditedAsset = """{"schemas":["urn:example:asset"],"label":"private-label"}""";

    private const string AuditedUser = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"audited"}
        """;

    private readonly CaptureAudit _audit = new();

    [Theory]
    [InlineData("audit-common", "a")]
    [InlineData("audit-split", null)]
    public async Task Get_RootSearchWithInconsistentConfiguration_Returns503AndAuditsOnlyTheAgreedContext(
        string actor,
        string? expectedInventory
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(HttpMethod.Get, "/lifecycle", actor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        using var error = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            "The root search configuration is inconsistent.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        var observation = await _audit.Events.Reader.ReadAsync(cancellationToken);
        Assert.Equal("Search", observation.Operation);
        Assert.Equal("TechnicalFailure", observation.Outcome);
        Assert.Equal(expectedInventory, observation.Tenant);
        Assert.Equal(expectedInventory, observation.Source);
        Assert.Equal(
            expectedInventory is null
                ? null
                : actor,
            observation.Actor);
    }

    [Theory]
    [InlineData("/custom/Assets")]
    [InlineData("/scim/v2/Users")]
    public async Task Get_FilteredCollection_AuditsTheSearchWithoutFilterValues(
        string collection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = collection + "?filter=" + Uri.EscapeDataString("id eq \"private-lookup\"");

        // Act
        using var response = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReadAsync(response, cancellationToken);
        Assert.Empty(
            body
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        var observation = await _audit.Events.Reader.ReadAsync(cancellationToken);
        Assert.Equal("Search", observation.Operation);
        Assert.Equal("cache", observation.Actor);
        Assert.Equal("a", observation.Tenant);
        Assert.Equal("a", observation.Source);
        Assert.Null(observation.ResourceEffect);
        Assert.DoesNotContain("private-lookup", JsonSerializer.Serialize(observation), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/scim/v2/Users")]
    [InlineData("/lifecycle/Users")]
    public async Task Post_AuthorizedUser_AuditsOneCommittedMutationForTheConfirmedInventory(
        string collection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(HttpMethod.Post, collection, "source-a", AuditedUser, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var first = await _audit.Events.Reader.ReadAsync(cancellationToken);
        Assert.Equal("Post", first.Operation);
        Assert.Equal("Committed", first.ResourceEffect);
        Assert.Equal("a", first.Tenant);
        Assert.Equal("a", first.Source);
        Assert.Equal("source-a", first.Actor);
    }

    [Theory]
    [InlineData("/scim/v2/Users")]
    [InlineData("/lifecycle/Users")]
    public async Task Get_AuditedUser_AuditsAReadWithoutEffectUnderItsOwnCorrelation(
        string collection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateIdAsync(collection, "source-a", AuditedUser, cancellationToken);
        var creation = await _audit.Events.Reader.ReadAsync(cancellationToken);

        // Act
        using var read = await SendAsync(HttpMethod.Get, collection + "/" + id, "source-a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var second = await _audit.Events.Reader.ReadAsync(cancellationToken);
        Assert.Equal("Get", second.Operation);
        Assert.Null(second.ResourceEffect);
        Assert.NotEqual(creation.CorrelationId, second.CorrelationId);
    }

    [Theory]
    [InlineData("GET", "/identity/Users", "Search", 401)]
    [InlineData("HEAD", "/identity/Users", "Search", 401)]
    [InlineData("GET", "/identity/Users/unknown", "Get", 401)]
    [InlineData("GET", "/search", "Search", 401)]
    [InlineData("GET", "/search/Groups", "Search", 401)]
    [InlineData("POST", "/search/.search", "Search", 401)]
    [InlineData("GET", "/catalog/Schemas", "Get", 401)]
    [InlineData("HEAD", "/schema/Schemas", "Head", 401)]
    [InlineData("POST", "/batch/Bulk", "Bulk", 401)]
    [InlineData("GET", "/async/AsyncResults/unknown", "Get", 401)]
    [InlineData("POST", "/events/Events/unknown/Poll", "Post", 404)]
    public async Task Send_IndividuallyMappedEndpoint_ReportsExactlyOneAnonymousAudit(
        string method,
        string path,
        string operation,
        int status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var standalone = await StartStandaloneAuditHostAsync(cancellationToken);

        // WHY: The client serves exactly the one host this test started and is disposed together with it.
        // ReSharper disable once ShortLivedHttpClient
        using var client = new HttpClient();
        client.Timeout = Timeout.InfiniteTimeSpan;
        client.BaseAddress = new Uri(standalone.Urls.Single());
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));

        // Act
        using var response = await client.SendAsync(request, cancellationToken);
        await standalone.StopAsync(cancellationToken);

        // Assert
        Assert.Equal(status, (int)response.StatusCode);
        var entry = await _audit.Events.Reader.ReadAsync(cancellationToken);
        Assert.Equal(operation, entry.Operation);
        Assert.Equal(status, entry.HttpStatus);
        Assert.Null(entry.Tenant);
        Assert.Null(entry.Source);
        Assert.Null(entry.ResourceEffect);
        Assert.False(_audit.Events.Reader.TryRead(out _));
    }

    [Fact]
    public async Task Send_TwoRequestsToAMappedEndpoint_ReportDistinctCorrelations()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var standalone = await StartStandaloneAuditHostAsync(cancellationToken);

        // WHY: The client serves exactly the one host this test started and is disposed together with it.
        // ReSharper disable once ShortLivedHttpClient
        using var client = new HttpClient();
        client.Timeout = Timeout.InfiniteTimeSpan;
        client.BaseAddress = new Uri(standalone.Urls.Single());

        // Act
        using var first = await client.GetAsync(new Uri("/identity/Users", UriKind.Relative), cancellationToken);
        using var second = await client.GetAsync(new Uri("/catalog/Schemas", UriKind.Relative), cancellationToken);
        await standalone.StopAsync(cancellationToken);

        // Assert
        var firstEntry = await _audit.Events.Reader.ReadAsync(cancellationToken);
        var secondEntry = await _audit.Events.Reader.ReadAsync(cancellationToken);
        Assert.NotEqual(firstEntry.CorrelationId, secondEntry.CorrelationId);
    }

    [Theory]
    [InlineData("/custom/Schemas", "GET", "Get")]
    [InlineData("/custom/Bulk", "OPTIONS", "Bulk")]
    public async Task Read_DiscoveryWithForgedSource_AuditsOnlyTheHostConfirmedInventory(
        string path,
        string method,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(
            new HttpMethod(method),
            path + "?source=forged",
            "source-a",
            cancellationToken);

        // Assert
        Assert.True(response.IsSuccessStatusCode);
        var entry = await _audit.Events.Reader.ReadAsync(cancellationToken);
        Assert.Equal(operation, entry.Operation);
        Assert.Equal("a", entry.Tenant);
        Assert.Equal("a", entry.Source);
        Assert.Null(entry.Actor);
        Assert.Null(entry.ResourceEffect);
    }

    [Fact]
    public async Task Delete_DiscoveryCollection_AuditsTheRefusedMethodWithTheResolvedInventory()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(HttpMethod.Delete, "/custom/Schemas", "source-a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        var entry = await _audit.Events.Reader.ReadAsync(cancellationToken);
        Assert.Equal("a", entry.Tenant);
        Assert.Equal("a", entry.Source);
    }

    [Fact]
    public async Task Options_AssetItem_AuditsTheAnswerWithTheResolvedInventory()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(
            HttpMethod.Options,
            "/custom/Assets/unassigned",
            "source-a",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var entry = await _audit.Events.Reader.ReadAsync(cancellationToken);
        Assert.Equal(("a", "a"), (entry.Tenant, entry.Source));
    }

    [Fact]
    public async Task Post_AuditSinkFailing_ReturnsCreatedAndCommitsTheResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _audit.Fail = true;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "/custom/Assets",
            "source-a",
            """{"schemas":["urn:example:asset"],"label":"retained"}""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var first = await ReadAsync(created, cancellationToken);
        using var read = await SendAsync(
            HttpMethod.Get,
            "/custom/Assets/"
            + first
                .RootElement
                .GetProperty("id")
                .GetString(),
            "source-a",
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var second = await ReadAsync(read, cancellationToken);
        Assert.Equal(
            "retained",
            second
                .RootElement
                .GetProperty("label")
                .GetString());
    }

    [Fact]
    public async Task Post_Asset_AuditsACommittedEffectWithoutTheSubmittedValues()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "/custom/Assets",
            "source-a",
            AuditedAsset,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var first = await _audit.Events.Reader.ReadAsync(cancellationToken);
        Assert.Equal("Committed", first.ResourceEffect);
        Assert.Equal("source-a", first.Actor);
        Assert.Equal("a", first.Source);
        Assert.Equal("a", first.Tenant);
        Assert.DoesNotContain("private-label", JsonSerializer.Serialize(first), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Put_IdenticalReplacement_AuditsNoChangeWithoutTheSubmittedValues()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateIdAsync("/custom/Assets", "source-a", AuditedAsset, cancellationToken);
        await _audit.Events.Reader.ReadAsync(cancellationToken);

        // Act
        using var replaced = await SendAsync(
            HttpMethod.Put,
            "/custom/Assets/" + id,
            "source-a",
            AuditedAsset,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        var unchanged = await _audit.Events.Reader.ReadAsync(cancellationToken);
        Assert.Equal("NoChange", unchanged.ResourceEffect);
        Assert.DoesNotContain("private-label", JsonSerializer.Serialize(unchanged), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Put_StaleIfMatch_Returns412AndAuditsARejectedRollback()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateIdAsync("/custom/Assets", "source-a", AuditedAsset, cancellationToken);
        await _audit.Events.Reader.ReadAsync(cancellationToken);

        // Act
        using var failed = await SendConditionalAsync(
            HttpMethod.Put,
            "/custom/Assets/" + id,
            "source-a",
            AuditedAsset,
            new EntityTagHeaderValue("\"stale\""),
            null,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, failed.StatusCode);
        var rollback = await _audit.Events.Reader.ReadAsync(cancellationToken);
        Assert.Equal("RolledBack", rollback.ResourceEffect);
        Assert.Equal("Rejected", rollback.Outcome);
    }

    [Fact]
    public async Task Get_UnresolvedCallerWithForgedTenant_AuditsAnUnavailableAccessWithoutCallerValues()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateIdAsync("/custom/Assets", "source-a", AuditedAsset, cancellationToken);
        var first = await _audit.Events.Reader.ReadAsync(cancellationToken);

        // Act
        using var unknown = await SendAsync(
            HttpMethod.Get,
            "/custom/Assets/" + id + "?tenant=forged-tenant",
            "foreign-actor",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        var denied = await _audit.Events.Reader.ReadAsync(cancellationToken);
        Assert.Equal("Unavailable", denied.Outcome);
        Assert.True(denied.Authenticated);
        Assert.Null(denied.Actor);
        Assert.Null(denied.Tenant);
        Assert.NotEqual(first.CorrelationId, denied.CorrelationId);
        var recorded = JsonSerializer.Serialize(denied);
        Assert.DoesNotContain("private-label", recorded, StringComparison.Ordinal);
        Assert.DoesNotContain("forged-tenant", recorded, StringComparison.Ordinal);
        Assert.DoesNotContain("foreign-actor", recorded, StringComparison.Ordinal);
    }

    private async Task<WebApplication> StartStandaloneAuditHostAsync(
        CancellationToken cancellationToken
    )
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        builder
            .Services
            .AddScimTestTransport()
            .AddAuthentication("test")
            .AddScheme<AuthenticationSchemeOptions, JourneyAuthentication>("test", _ => { });

        builder.Services.AddSingleton<IScimAccessAudit>(_audit);
        builder.Services.AddScoped<IScimResourceService>(_ => throw new InvalidOperationException());
        builder.Services.AddScoped<IScimProvisioningAccessResolver, ScimDeniedProvisioningResolver>();
        builder.Services.AddScimTestChannels(ScimResourceCatalog.Standard, "tenant");
        builder.Services.AddScoped<IScimDiscoveryAccessResolver>(_ => throw new InvalidOperationException());
        var standalone = builder.Build();
        standalone.UseAuthentication();
        standalone
            .MapGroup("/identity")
            .MapScimIdentities();

        standalone
            .MapGroup("/search")
            .MapScimSearch();

        standalone
            .MapGroup("/catalog")
            .MapScimDiscovery();

        standalone
            .MapGroup("/schema")
            .MapScimSchemas();

        standalone
            .MapGroup("/batch")
            .MapScimBulk();

        standalone
            .MapGroup("/async")
            .MapScimAsyncResults();

        standalone
            .MapGroup("/events")
            .MapScimSetDelivery();

        await standalone.StartAsync(cancellationToken);

        return standalone;
    }

    private sealed class CaptureAudit : IScimAccessAudit
    {
        internal Channel<ScimAccessObservation> Events { get; } = Channel.CreateUnbounded<ScimAccessObservation>();
        internal bool Fail { get; set; }

        public Task RecordAsync(
            ScimAccessObservation observation,
            CancellationToken cancellationToken
        ) => Fail
            ? Task.FromException(new InvalidOperationException("Audit store unavailable."))
            : Events
                .Writer
                .WriteAsync(observation, cancellationToken)
                .AsTask();
    }
}
