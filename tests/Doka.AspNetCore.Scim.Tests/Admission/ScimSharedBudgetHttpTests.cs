using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Admission;

public sealed partial class ScimSharedBudgetHttpTests
{
    private const string Occupied = "The configured SCIM operation capacity is occupied.";
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private const string BulkSchema = "urn:ietf:params:scim:api:messages:2.0:BulkRequest";
    private const string SearchSchema = "urn:ietf:params:scim:api:messages:2.0:SearchRequest";

    private static readonly string[] s_requests =
    [
        "GET /Users/{id}",
        "GET /Users",
        "POST /Users/.search",
        "POST /Users",
        "PUT /Users/{id}",
        "PATCH /Users/{id}",
        "DELETE /Users/{id}",
        "POST /Bulk",
        "GET /Me",
        "PATCH /Me",
        "GET /Schemas",
        "GET /Schemas/{id}",
        "GET /ResourceTypes",
        "GET /ResourceTypes/{id}",
        "GET /ServiceProviderConfig",
    ];

    /// <summary>Every request class in flight, paired with every other class that arrives meanwhile.</summary>
    public static TheoryData<string, string> Pairs
    {
        get
        {
            var pairs = new TheoryData<string, string>();
            foreach (var inFlight in s_requests)
            {
                foreach (var arriving in s_requests.Where(request => request != inFlight))
                {
                    pairs.Add(inFlight, arriving);
                }
            }

            return pairs;
        }
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task Request_WhileARequestOfAnotherClassHoldsTheOnlyPermit_Returns503(
        string inFlight,
        string arriving
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var subject = new Subject();
        var resources = new ResourceCommands();
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = Capabilities(),
            ConfigureServices = Capacity(1, subject),
            Interceptors = [resources],
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var firstId = await CreateAsync(host, "first", cancellationToken);
        var target = await host.CreateUserAsync("second", cancellationToken);
        var secondId = Assert.IsType<string>(
            target
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        var first = Describe(inFlight, firstId, "in-flight");
        var second = Describe(arriving, secondId, "arriving");
        subject.ResourceId = first.Path == "/Me"
            ? firstId
            : secondId;

        var held = await HoldAsync(host, policy, first, cancellationToken);
        var users = await host.CountAsync<ScimUser>(cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var resourceCommandsOfTheSetup = resources.Count;
        resources.Reset();

        // Act
        var rejection = await RejectionAsync(SendAsync(host, second, cancellationToken), cancellationToken);
        var resourceCommands = resources.Count;
        var usersAfterwards = await host.CountAsync<ScimUser>(cancellationToken);
        var journalAfterwards = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var (finished, text) = await held.FinishAsync(cancellationToken);
        var (targetAfterwardsStatus, targetAfterwards) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users/" + secondId,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, targetAfterwardsStatus);
        AssertOccupied(rejection);

        // The rejected request read and wrote no resource; the request in flight was held before its own store work.
        Assert.NotEqual(0, resourceCommandsOfTheSetup);
        Assert.Equal(0, resourceCommands);
        Assert.Equal(users, usersAfterwards);
        Assert.Equal(journal, journalAfterwards);
        Assert.Equal(
            target
                .GetProperty("meta")
                .GetProperty("version")
                .GetString(),
            targetAfterwards
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());

        Assert.Equal(
            "second",
            targetAfterwards
                .GetProperty("userName")
                .GetString());

        Assert.True(first.Success == finished, $"{inFlight}: {(int)finished} {text}");
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task Request_AfterARequestOfAnotherClassReturnedTheOnlyPermit_IsProcessed(
        string inFlight,
        string arriving
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var subject = new Subject();
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = Capabilities(),
            ConfigureServices = Capacity(1, subject),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var firstId = await CreateAsync(host, "first", cancellationToken);
        var secondId = await CreateAsync(host, "second", cancellationToken);
        var first = Describe(inFlight, firstId, "in-flight");
        var second = Describe(arriving, secondId, "arriving");
        subject.ResourceId = first.Path == "/Me"
            ? firstId
            : secondId;

        var held = await HoldAsync(host, policy, first, cancellationToken);
        var (finished, finishedText) = await held.FinishAsync(cancellationToken);

        // Act
        var (status, text) = await ReadAsync(SendAsync(host, second, cancellationToken), cancellationToken);

        // Assert
        Assert.True(first.Success == finished, $"{inFlight}: {(int)finished} {finishedText}");
        Assert.True(second.Success == status, $"{arriving}: {(int)status} {text}");
    }

    [Fact]
    public async Task Search_TwoOfThreePermitsHeldByAReadAndABulk_IsAdmitted()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { ConfigureServices = Capacity(3) };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, "first", cancellationToken);
        var read = await HoldAsync(host, policy, Describe("GET /Users/{id}", id, "read"), cancellationToken);
        var bulk = await HoldAsync(host, policy, Describe("POST /Bulk", id, "bulk"), cancellationToken);

        // Act
        var (status, text) = await ReadAsync(
            SendAsync(host, Describe("POST /Users/.search", id, "search"), cancellationToken),
            cancellationToken);

        var (readStatus, _) = await read.FinishAsync(cancellationToken);
        var (bulkStatus, _) = await bulk.FinishAsync(cancellationToken);

        // Assert
        Assert.True(status == HttpStatusCode.OK, $"{(int)status} {text}");
        Assert.Equal(HttpStatusCode.OK, readStatus);
        Assert.Equal(HttpStatusCode.OK, bulkStatus);
    }

    [Fact]
    public async Task Search_AllThreePermitsHeldByAReadAWriteAndABulk_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { ConfigureServices = Capacity(3) };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, "first", cancellationToken);
        var other = await CreateAsync(host, "second", cancellationToken);
        var read = await HoldAsync(host, policy, Describe("GET /Users/{id}", id, "read"), cancellationToken);
        var write = await HoldAsync(host, policy, Describe("PATCH /Users/{id}", other, "write"), cancellationToken);
        var bulk = await HoldAsync(host, policy, Describe("POST /Bulk", id, "bulk"), cancellationToken);

        // Act
        var rejection = await RejectionAsync(
            SendAsync(host, Describe("POST /Users/.search", id, "search"), cancellationToken),
            cancellationToken);

        var (readStatus, _) = await read.FinishAsync(cancellationToken);
        var (writeStatus, _) = await write.FinishAsync(cancellationToken);
        var (bulkStatus, _) = await bulk.FinishAsync(cancellationToken);

        // Assert
        AssertOccupied(rejection);
        Assert.Equal(HttpStatusCode.OK, readStatus);
        Assert.Equal(HttpStatusCode.OK, writeStatus);
        Assert.Equal(HttpStatusCode.OK, bulkStatus);
    }
}
