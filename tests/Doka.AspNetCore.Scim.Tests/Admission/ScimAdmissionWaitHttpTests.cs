using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Admission;

public sealed class ScimAdmissionWaitHttpTests
{
    private const string Occupied = "The configured SCIM operation capacity is occupied.";
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private const string BulkSchema = "urn:ietf:params:scim:api:messages:2.0:BulkRequest";
    private const string CreateUser = $$"""{"schemas":["{{UserSchema}}"],"userName":"created"}""";

    [Theory]
    [InlineData(null)]
    [InlineData(600)]
    public async Task Create_QueueWaitExpires_Returns503WithoutRetryAfterOrEffect(
        int? maximumWaitSeconds
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimJumpClock();
        var probe = new ScimAdmissionProbe(Waiting(maximumWaitSeconds), clock);
        await using var host = await ScimProviderTestHost.StartAsync(Policy(probe, clock, false), cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var holder = await probe.Budget.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        probe.Reset();

        // Act
        var sending = host.SendAsync(HttpMethod.Post, "/Users", cancellationToken, CreateUser);
        await ScimAdmissionProbe.ReachedAsync(probe.QueuedAsync(cancellationToken), sending);
        clock.Jump(TimeSpan.FromSeconds(maximumWaitSeconds ?? 1));
        using var rejected = await sending;
        var text = await rejected.Content.ReadAsStringAsync(cancellationToken);
        var granted = probe.Peak;
        var free = await probe.Budget.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        holder?.Dispose();
        var (createdStatus, created) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22created%22",
            cancellationToken);

        var journalAfter = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, createdStatus);
        Assert.NotNull(holder);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, rejected.StatusCode);
        Assert.False(rejected.Headers.Contains("Retry-After"));
        AssertOccupied(text);
        Assert.Equal(0, granted);
        Assert.Null(free);
        Assert.Equal(journal, journalAfter);
        Assert.Equal(
            0,
            created
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task Create_PermitReturnedBeforeTheQueueWaitExpires_IsProcessed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimJumpClock();
        var probe = new ScimAdmissionProbe(Waiting(600), clock);
        await using var host = await ScimProviderTestHost.StartAsync(Policy(probe, clock, false), cancellationToken);
        var holder = await probe.Budget.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        probe.Reset();

        // Act
        var sending = host.SendAsync(HttpMethod.Post, "/Users", cancellationToken, CreateUser);
        await ScimAdmissionProbe.ReachedAsync(probe.QueuedAsync(cancellationToken), sending);
        clock.Jump(TimeSpan.FromSeconds(540));
        holder?.Dispose();
        using var response = await sending;
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        using var user = JsonDocument.Parse(text);
        Assert.NotNull(holder);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(
            "created",
            user
                .RootElement
                .GetProperty("userName")
                .GetString());

        Assert.Equal(1, probe.Waited);
        Assert.Equal(1, probe.Entries);
    }

    [Fact]
    public async Task PostBulk_QueueWaitOfOneOperationExpires_Reports503ForThatOperationAndKeepsTheOthers()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimJumpClock();
        var probe = new ScimAdmissionProbe(Waiting(null), clock);
        await using var host = await ScimProviderTestHost.StartAsync(Policy(probe, clock, false), cancellationToken);
        var existing = await host.CreateUserAsync("existing", cancellationToken);
        var id = Assert.IsType<string>(
            existing
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        IScimAdmissionLease? other = null;

        // Reading and preparing the request are entries 1 and 2; its operations are 3, 4 and 5.
        probe.BeforeEntry = entry =>
        {
            if (entry == 4)
            {
                other = probe.Budget.TryEnter(ScimAdmissionUse.Request);
            }
            else if (entry == 5)
            {
                other?.Dispose();
            }

            return Task.CompletedTask;
        };

        probe.Reset();

        // Act
        var sending = host.SendAsync(HttpMethod.Post, "/Bulk", cancellationToken, Bulk(id));
        await ScimAdmissionProbe.ReachedAsync(probe.QueuedAsync(cancellationToken), sending);
        clock.Jump(TimeSpan.FromSeconds(1));
        using var response = await sending;
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
        var (appliedStatus, applied) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22created%22%20or%20userName%20eq%20%22later%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.OK, appliedStatus);
        using var reply = JsonDocument.Parse(text);
        var operations = reply
            .RootElement
            .GetProperty("Operations")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Retry-After"));
        Assert.Equal(
            ["201", "503", "201"],
            operations.Select(operation => operation
                .GetProperty("status")
                .GetString()));

        AssertOccupied(
            operations[1]
                .GetProperty("response")
                .GetRawText());

        Assert.Equal(
            existing
                .GetProperty("meta")
                .GetProperty("version")
                .GetString(),
            after
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());

        Assert.Equal(
            2,
            applied
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task PostBulk_ReservedAndItsQueueWaitExpires_Returns503BeforeAnyOperation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimJumpClock();
        var probe = new ScimAdmissionProbe(Waiting(null), clock);
        await using var host = await ScimProviderTestHost.StartAsync(Policy(probe, clock, true), cancellationToken);
        var existing = await host.CreateUserAsync("existing", cancellationToken);
        var id = Assert.IsType<string>(
            existing
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var holder = await probe.Budget.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        probe.Reset();

        // Act
        var sending = host.SendAsync(HttpMethod.Post, "/Bulk", cancellationToken, Bulk(id));
        await ScimAdmissionProbe.ReachedAsync(probe.QueuedAsync(cancellationToken), sending);
        clock.Jump(TimeSpan.FromSeconds(1));
        using var rejected = await sending;
        var text = await rejected.Content.ReadAsStringAsync(cancellationToken);
        var entries = probe.Entries;
        holder?.Dispose();
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
        var journalAfter = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.NotNull(holder);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, rejected.StatusCode);
        Assert.False(rejected.Headers.Contains("Retry-After"));
        AssertOccupied(text);
        Assert.Equal(1, entries);
        Assert.Equal(journal, journalAfter);
        Assert.Equal(
            "existing",
            after
                .GetProperty("userName")
                .GetString());
    }

    private static ScimAdmissionOptions Waiting(
        int? maximumWaitSeconds
    ) => maximumWaitSeconds is { } seconds
        ? new ScimAdmissionOptions
        {
            Capacity = 1,
            AllowWaiting = true,
            MaximumWait = TimeSpan.FromSeconds(seconds),
        }
        : new ScimAdmissionOptions
        {
            Capacity = 1,
            AllowWaiting = true,
        };

    private static ScimProviderTestPolicy Policy(
        ScimAdmissionProbe probe,
        ScimJumpClock clock,
        bool reserve
    ) => new()
    {
        BulkOptions = new ScimBulkOptions { ReserveSerialRequest = reserve },
        ConfigureServices = services => services
            .AddSingleton<TimeProvider>(clock)
            .AddSingleton<IScimAdmissionCoordinator>(probe),
    };

    private static string Bulk(
        string id
    ) => $$$"""
        {"schemas":["{{{BulkSchema}}}"],"Operations":[{"method":"POST","path":"/Users","bulkId":"one",
        "data":{"schemas":["{{{UserSchema}}}"],"userName":"created"}},{"method":"PATCH","path":"/Users/{{{id}}}",
        "data":{"schemas":["{{{PatchSchema}}}"],"Operations":[{"op":"replace","path":"userName","value":"changed"}]}},
        {"method":"POST","path":"/Users","bulkId":"two","data":{"schemas":["{{{UserSchema}}}"],"userName":"later"}}]}
        """;

    private static void AssertOccupied(
        string text
    )
    {
        using var error = JsonDocument.Parse(text);
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            Assert
                .Single(
                    error
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            "503",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            Occupied,
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
    }
}
