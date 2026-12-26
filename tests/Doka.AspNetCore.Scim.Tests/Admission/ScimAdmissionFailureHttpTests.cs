using Doka.AspNetCore.Scim.Admission;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Admission;

public sealed class ScimAdmissionFailureHttpTests
{
    private const string Unavailable = "The SCIM operation capacity could not be confirmed.";
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string BulkSchema = "urn:ietf:params:scim:api:messages:2.0:BulkRequest";
    private const int EntryFailed = 4019;
    private const int ReturnFailed = 4018;

    public static TheoryData<string> Requests => ["POST /Users", "GET /Users/{id}", "POST /Bulk", "GET /Users"];

    public static MatrixTheoryData<string, string> FailedRequests => new(
        Requests.Select(row => row.Data),
        [ScimFailingAdmission.NotDatabase, ScimFailingAdmission.Database]);

    [Theory]
    [MemberData(nameof(FailedRequests))]
    public async Task Request_CoordinatorFails_Returns503WithoutEffectAndLogsTheRefusal(
        string request,
        string failure
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (coordinator, log, policy) = Arrange(false);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        coordinator.Fail(() => ScimFailingAdmission.Failure(failure));

        // Act
        using var response = await SendAsync(host, request, id, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        coordinator.Recover();
        var journalAfter = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        AssertUnavailable(text);
        Assert.False(response.Headers.Contains("Retry-After"));
        Assert.Equal(journal, journalAfter);
        Assert.Contains(log.Entries, entry => entry is { EventId: EntryFailed, Level: LogLevel.Warning });
    }

    [Theory]
    [MemberData(nameof(Requests))]
    public async Task Request_AfterTheCoordinatorRecovered_IsProcessed(
        string request
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (coordinator, _, policy) = Arrange(false);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        coordinator.Fail(() => ScimFailingAdmission.Failure(ScimFailingAdmission.NotDatabase));
        using var refused = await SendAsync(host, request, id, cancellationToken);
        coordinator.Recover();

        // Act
        using var response = await SendAsync(host, request, id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.True(
            (int)response.StatusCode is 200 or 201,
            $"{request}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(cancellationToken)}");
    }

    [Theory]
    [InlineData(ScimFailingAdmission.NotDatabase, null, new[] { "201", "503", "201" })]
    [InlineData(ScimFailingAdmission.Database, null, new[] { "201", "503", "201" })]
    [InlineData(ScimFailingAdmission.NotDatabase, 1, new[] { "201", "503", "424" })]
    public async Task PostBulk_CoordinatorFailsBeforeTheSecondOperation_KeepsTheAppliedPartsAndAttributesTheRefusal(
        string failure,
        int? failOnErrors,
        string[] statuses
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (coordinator, _, policy) = Arrange(false);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var users = await host.CountAsync<ScimUser>(cancellationToken);

        // WHY: Reading and preparing the request are entries 1 and 2; its operations are 3, 4 and 5.
        coordinator.FailEntry(4, () => ScimFailingAdmission.Failure(failure));

        // Act
        var (replyStatus, reply) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Bulk",
            cancellationToken,
            Bulk(failOnErrors));

        var usersAfter = await host.CountAsync<ScimUser>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, replyStatus);
        var operations = reply
            .GetProperty("Operations")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(
            statuses,
            operations
                .Select(operation => operation
                    .GetProperty("status")
                    .GetString())
                .ToArray());

        AssertUnavailable(
            operations[1]
                .GetProperty("response")
                .GetRawText());

        Assert.Equal(users + statuses.Count(status => status == "201"), usersAfter);
    }

    [Theory]
    [InlineData(ScimFailingAdmission.NotDatabase)]
    [InlineData(ScimFailingAdmission.Database)]
    public async Task PostBulk_ReservedAndTheCoordinatorFails_Returns503BeforeAnyOperation(
        string failure
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (coordinator, _, policy) = Arrange(true);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var users = await host.CountAsync<ScimUser>(cancellationToken);

        // WHY: The serial reservation is the first entry of the request.
        coordinator.FailEntry(1, () => ScimFailingAdmission.Failure(failure));

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, "/Bulk", cancellationToken, Bulk(null));
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        var usersAfter = await host.CountAsync<ScimUser>(cancellationToken);
        var (repeatedStatus, repeated) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Bulk",
            cancellationToken,
            Bulk(null));

        // Assert
        Assert.Equal(HttpStatusCode.OK, repeatedStatus);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        AssertUnavailable(text);
        Assert.Equal(users, usersAfter);
        Assert.Equal(
            3,
            repeated
                .GetProperty("Operations")
                .GetArrayLength());
    }

    [Fact]
    public async Task Create_CoordinatorAnswersWithItsOwnProtocolError_PassesTheAnswerThrough()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (coordinator, log, policy) = Arrange(false);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        coordinator.Fail(() => new ScimProtocolException(429, null, "The installation budget is exhausted."));

        // Act
        var (errorStatus, error) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users",
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"refused"}""");

        // Assert
        Assert.Equal(HttpStatusCode.TooManyRequests, errorStatus);
        Assert.Equal(
            "The installation budget is exhausted.",
            error
                .GetProperty("detail")
                .GetString());

        Assert.False(error.TryGetProperty("scimType", out _));
        Assert.DoesNotContain(log.Entries, entry => entry.EventId == EntryFailed);
    }

    [Fact]
    public async Task Create_CoordinatorFailsToTakeThePermitBack_Returns201AndLogsTheKeptPermit()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (coordinator, log, policy) = Arrange(false);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        coordinator.FailsReturn = true;

        // Act
        var created = await host.CreateUserAsync("kept", cancellationToken);
        coordinator.FailsReturn = false;
        var stored = await host.CountAsync<ScimUser>(cancellationToken);

        // Assert
        Assert.Equal(
            "kept",
            created
                .GetProperty("userName")
                .GetString());

        Assert.Equal(1, stored);
        Assert.Contains(log.Entries, entry => entry is { EventId: ReturnFailed, Level: LogLevel.Warning });
    }

    [Fact]
    public async Task EnterAsync_CallerCancelsTheWait_PropagatesTheCancellation()
    {
        // Arrange
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await caller.CancelAsync();
        var coordinator = new ScimFailingAdmission();
        var log = new ScimTestLog();
        await using var services = new ServiceCollection()
            .AddLogging(logging => logging.AddProvider(log))
            .AddSingleton<IScimAdmissionCoordinator>(coordinator)
            .BuildServiceProvider();

        var http = new DefaultHttpContext { RequestServices = services };
        coordinator.Fail(() => new OperationCanceledException());

        // Act
        var failure = await Record.ExceptionAsync(async () => await ScimAdmission.EnterAsync(http, caller.Token));

        // Assert
        Assert.IsType<OperationCanceledException>(failure);
        Assert.DoesNotContain(log.Entries, entry => entry.EventId == EntryFailed);
    }

    [Fact]
    public async Task EnterAsync_CoordinatorTimesOutOnItsOwn_Throws503AndLogs()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var coordinator = new ScimFailingAdmission();
        var log = new ScimTestLog();
        await using var services = new ServiceCollection()
            .AddLogging(logging => logging.AddProvider(log))
            .AddSingleton<IScimAdmissionCoordinator>(coordinator)
            .BuildServiceProvider();

        var http = new DefaultHttpContext { RequestServices = services };
        coordinator.Fail(() => new OperationCanceledException());

        // Act
        var failure = await Record.ExceptionAsync(async () => await ScimAdmission.EnterAsync(http, cancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        Assert.Contains(log.Entries, entry => entry.EventId == EntryFailed);
    }

    private static (ScimFailingAdmission Coordinator, ScimTestLog Log, ScimProviderTestPolicy Policy) Arrange(
        bool reserve
    )
    {
        var coordinator = new ScimFailingAdmission();
        var log = new ScimTestLog();

        return (coordinator, log, new ScimProviderTestPolicy
        {
            Log = log,
            BulkOptions = new ScimBulkOptions { ReserveSerialRequest = reserve },
            ConfigureServices = services => services.AddSingleton<IScimAdmissionCoordinator>(coordinator),
        });
    }

    private static async Task<string> CreateAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    ) => Assert.IsType<string>(
        (await host.CreateUserAsync("existing", cancellationToken))
        .GetProperty("id")
        .GetString(),
        exactMatch: false);

    private static Task<HttpResponseMessage> SendAsync(
        ScimProviderTestHost host,
        string request,
        string id,
        CancellationToken cancellationToken
    ) => request switch
    {
        "POST /Bulk" => host.SendAsync(HttpMethod.Post, "/Bulk", cancellationToken, Bulk(null)),
        "POST /Users" => host.SendAsync(
            HttpMethod.Post,
            "/Users",
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"second"}"""),
        "GET /Users" => host.SendAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22existing%22",
            cancellationToken),
        _ => host.SendAsync(HttpMethod.Get, "/Users/" + id, cancellationToken),
    };

    private static string Bulk(
        int? failOnErrors
    )
    {
        var fail = failOnErrors is null
            ? ""
            : $$""","failOnErrors":{{failOnErrors}}""";

        return $$$"""
            {"schemas":["{{{BulkSchema}}}"]{{{fail}}},"Operations":[{{{Create("one")}}},{{{Create("two")}}},
            {{{Create("three")}}}]}
            """;
    }

    private static string Create(
        string name
    ) => $$$"""
        {"method":"POST","path":"/Users","bulkId":"{{{name}}}","data":{"schemas":["{{{UserSchema}}}"],
        "userName":"{{{name}}}-{{{Guid.NewGuid():N}}}"}}
        """;

    private static void AssertUnavailable(
        string text
    )
    {
        using var error = JsonDocument.Parse(text);
        Assert.Equal(
            "503",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            Unavailable,
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
    }
}
