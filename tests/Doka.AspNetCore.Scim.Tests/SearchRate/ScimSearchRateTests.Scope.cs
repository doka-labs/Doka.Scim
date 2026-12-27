using System.IO;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Microsoft.Data.Sqlite;

namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    [Theory]
    [InlineData("Users?startIndex=1&count=0")]
    [InlineData("Users?cursor&count=1")]
    [InlineData("?count=0")]
    public async Task Search_ClientSpentItsBudgetOnOffsetCursorAndRootSearches_Returns429ForEachKind(
        string next
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(
            new ScimSearchRateOptions { Client = new ScimSearchRateBudget(3, 1, TimeSpan.FromHours(1)) },
            cancellationToken);

        Reply[] spent =
        [
            await GetAsync(host, "Users?startIndex=1&count=0", "a", cancellationToken),
            await GetAsync(host, "Users?cursor&count=1", "a", cancellationToken),
            await GetAsync(host, "?count=0", "a", cancellationToken),
        ];

        Assert.All(spent, reply => Assert.Equal(HttpStatusCode.OK, reply.Status));

        // Act
        var reply = await GetAsync(host, next, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_NewerPolicySplitsTheSpentSharedBudgetPerInstance_Returns429WithoutAFreshReserve()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var shared = await StartAsync(OneClientUnitPerHour(), cancellationToken);
        await GetAsync(shared, Users, "a", cancellationToken);
        var split = await StartAsync(InstanceUnitPerHour(2), cancellationToken);

        // Act
        var reply = await GetAsync(split, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_NewerPolicyReturnsToTheSharedBudget_Returns429WithoutAFreshReserve()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var split = await StartAsync(InstanceUnitPerHour(1), cancellationToken);
        await GetAsync(split, Users, "a", cancellationToken);
        var shared = await StartAsync(OneClientUnitPerHour() with { PolicyRevision = 2 }, cancellationToken);

        // Act
        var reply = await GetAsync(shared, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_BudgetTableMissing_Returns500()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(new ScimSearchRateOptions(), cancellationToken);
        await using var db = new SqliteConnection("Data Source=" + _db + ";Pooling=False;Default Timeout=0");
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "DROP TABLE Rate_ScimSearchRateState";
        await command.ExecuteNonQueryAsync(cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, reply.Status);
    }

    [Fact]
    public async Task Send_RateStorageUnavailable_ServesWriteReadAndDiscoveryBesideTheRefusedSearch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var modes = new FaultSwitch { Fail = true };
        var host = await StartAsync(
            new ScimSearchRateOptions(),
            services =>
            {
                ReplaceStore(services, modes);
                services.AddSingleton<IScimDiscoveryAccessResolver, OpenDiscovery>();
            },
            cancellationToken);

        // Act
        var search = await GetAsync(host, Users, "a", cancellationToken);
        var (created, location) = await CreateUserAsync(host, "beside", cancellationToken);
        var read = await GetAsync(host, location, "a", cancellationToken);
        var discovery = await GetAsync(host, "ServiceProviderConfig", "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.ServiceUnavailable, search);
        Assert.Equal(HttpStatusCode.Created, created);
        Assert.Equal(HttpStatusCode.OK, read.Status);
        Assert.Equal(HttpStatusCode.OK, discovery.Status);
    }

    [Fact]
    public async Task Search_TwoSearchesOnTheEmergencyBudget_LogOneEntryWithEvent4010()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        var failover = await ArrangeFailoverAsync(FailoverStage.Started, cancellationToken);
        failover.Modes.Fail = true;
        var host = await StartLoggedFailoverAsync(failover, failover.Config, log, cancellationToken);

        // Act
        await GetAsync(host, Users, "a", cancellationToken);
        await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        var entry = Assert.Single(log.Entries, entry => entry.EventId is 4010 or 4011);
        Assert.Equal(4010, entry.EventId);
        Assert.Equal(LogLevel.Warning, entry.Level);
    }

    [Fact]
    public async Task Search_TwoSearchesReturnToTheSharedBudgetAtOnce_BothRunAndLogOneReturnWithEvent4011()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        var failover = await ArrangeFailoverAsync(FailoverStage.RestartRejected, cancellationToken);
        var emergency = failover.Config.Emergency;
        Assert.NotNull(emergency);
        var arrived = 0;
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var config = failover.Config with
        {
            // WHY: Both searches read the emergency mark before either may return, so they clear the same mark.
            Emergency = emergency with
            {
                MayReturnToShared = async (_, innerCancellationToken) =>
                {
                    if (Interlocked.Increment(ref arrived) == 2)
                    {
                        both.SetResult();
                    }

                    await both.Task.WaitAsync(innerCancellationToken);

                    return true;
                },
            },
        };

        var host = await StartLoggedFailoverAsync(failover, config, log, cancellationToken);

        // Act
        var replies = await Task.WhenAll(
            GetAsync(host, Users, "a", cancellationToken),
            GetAsync(host, Users, "b", cancellationToken));

        // Assert
        Assert.All(replies, reply => Assert.Equal(HttpStatusCode.OK, reply.Status));
        var entry = Assert.Single(log.Entries, entry => entry.EventId is 4010 or 4011);
        Assert.Equal(4011, entry.EventId);
    }

    [Fact]
    public async Task Search_OtherClientAfterRefusalsUnderInstallationFirst_Returns429FromTheDrainedAggregate()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(
            new ScimSearchRateOptions
            {
                Acquisition = ScimSearchRateAcquisition.InstallationFirst,
                Client = new ScimSearchRateBudget(1, 1, TimeSpan.FromDays(1)),
                Aggregate = new ScimSearchRateBudget(2, 1, TimeSpan.FromDays(1)),
            },
            cancellationToken);

        await GetAsync(host, Users, "a", cancellationToken);
        await GetAsync(host, Users, "a", cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "b", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_SharedStorageFailsWithAKeyedEmergencyStorage_Returns200FromThatDatabase()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var modes = new FaultSwitch { Fail = true };
        var budget = new ScimSearchRateBudget(1, 1, TimeSpan.FromHours(1));
        var host = await StartAsync(
            new ScimSearchRateOptions
            {
                Instance = "one",
                Emergency = new ScimSearchRateEmergency(
                    "keyed",
                    budget,
                    budget,
                    _time
                        .GetUtcNow()
                        .AddHours(1),
                    services => services.GetRequiredKeyedService<IScimSearchRateStorage>("emergency-search"),
                    (_, _) => Task.FromResult(false)),
            },
            services =>
            {
                ReplaceStore(services, modes);
                services.AddDbContext<EmergencyDb>(db => db
                    .UseSqlite(
                        "Data Source=" + _db + "-offline;Pooling=False;Default Timeout=0",
                        provider => provider.UseScim())
                    .UseScimStore("Rate_"));

                services.AddScimSearchRateStorage<EmergencyDb>("emergency-search");
            },
            cancellationToken);

        await using (var scope = _apps[^1]
            .Services
            .CreateAsyncScope())
        {
            await scope
                .ServiceProvider
                .GetRequiredService<EmergencyDb>()
                .Database
                .EnsureCreatedAsync(cancellationToken);
        }

        // Act
        var admitted = await GetAsync(host, Users, "a", cancellationToken);
        var beyond = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, admitted.Status);
        AssertRejected(HttpStatusCode.TooManyRequests, beyond);
    }

    [Fact]
    public async Task Search_CandidateCapacityBelowTheComparisonsOfTheFilter_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(
            new ScimSearchRateOptions
            {
                CanComparePassword = _ => true,
                CandidateClient = new ScimSearchRateBudget(1, 1, TimeSpan.FromMinutes(1)),
            },
            cancellationToken);

        // Act
        var reply = await PostAsync(host, "Users/.search", "a", RepeatedPasswordSearch(2), cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.ServiceUnavailable, reply);
    }

    [Fact]
    public async Task Search_OtherClientFiftyNineSecondsAfterTheCandidateReserveWasSpent_Returns429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(new ScimSearchRateOptions { CanComparePassword = _ => true }, cancellationToken);
        await PostAsync(host, "Users/.search", "first", RepeatedPasswordSearch(100), cancellationToken);
        _time.Advance(TimeSpan.FromSeconds(59));

        // Act
        var reply = await PostAsync(host, "Users/.search", "second", RepeatedPasswordSearch(100), cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_OtherClientOneMinuteAfterTheCandidateReserveWasSpent_Returns400AfterAdmission()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(new ScimSearchRateOptions { CanComparePassword = _ => true }, cancellationToken);
        await PostAsync(host, "Users/.search", "first", RepeatedPasswordSearch(100), cancellationToken);
        _time.Advance(TimeSpan.FromMinutes(1));

        // Act
        var reply = await PostAsync(host, "Users/.search", "second", RepeatedPasswordSearch(100), cancellationToken);

        // Assert
        AssertUnsupported(reply);
    }

    [Theory]
    [InlineData("\"count\":10")]
    [InlineData("\"count\":10,\"startIndex\":2")]
    [InlineData("\"count\":10,\"cursor\":\"\"")]
    public async Task Search_PasswordComparisonWithoutThePermissionOnAnyPage_Returns400(
        string page
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(new ScimSearchRateOptions(), cancellationToken);
        var body = $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],{{page}},
            "filter":"password eq \"synthetic\""}
            """;

        // Act
        var reply = await PostAsync(host, "Users/.search", "a", body, cancellationToken);

        // Assert
        AssertUnsupported(reply);
    }

    private static ScimSearchRateOptions InstanceUnitPerHour(
        long revision
    ) => OneClientUnitPerHour() with
    {
        Instance = "one",
        InstanceBudgets = true,
        PolicyRevision = revision,
    };

    private Task<HttpClient> StartLoggedFailoverAsync(
        Failover failover,
        ScimSearchRateOptions config,
        ScimTestLog log,
        CancellationToken cancellationToken
    ) => StartAsync(
        config,
        services =>
        {
            ReplaceStore(services, failover.Modes);
            services.AddSingleton<ILoggerProvider>(log);
        },
        cancellationToken);

    private static async Task<(HttpStatusCode Status, string Location)> CreateUserAsync(
        HttpClient host,
        string userName,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("Users", UriKind.Relative));
        request.Content = new StringContent(
            $$"""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{userName}}"}""",
            Encoding.UTF8,
            "application/scim+json");

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "a");
        using var response = await host.SendAsync(request, cancellationToken);
        var location = response.Headers.Location;
        Assert.NotNull(location);

        return (response.StatusCode, "Users/" + Path.GetFileName(location.AbsolutePath));
    }

    private sealed class EmergencyDb : DbContext
    {
        public EmergencyDb(
            DbContextOptions<EmergencyDb> options
        ) : base(options) { }
    }

    private sealed class OpenDiscovery : IScimDiscoveryAccessResolver
    {
        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimDiscoveryAccess?>(
            new ScimDiscoveryAccess(
                "tenant",
                "source",
                new Uri("https://scim.example/"),
                _ => true,
                (_, _) => true,
                resourceTypes: [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group],
                capabilities: new ScimServiceCapabilities(
                    [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Test bearer authentication.")],
                    false,
                    false,
                    false,
                    false,
                    false,
                    bulkMaxOperations: 0)));
    }
}
