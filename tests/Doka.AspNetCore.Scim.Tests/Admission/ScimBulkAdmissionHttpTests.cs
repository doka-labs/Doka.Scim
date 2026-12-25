using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Admission;

public sealed partial class ScimBulkAdmissionHttpTests
{
    private const string Occupied = "The configured SCIM operation capacity is occupied.";
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private const string BulkSchema = "urn:ietf:params:scim:api:messages:2.0:BulkRequest";

    // Long enough that only a test decides whether a queued entry is served, and short enough to end a defect.
    private static readonly TimeSpan s_longWait = TimeSpan.FromMinutes(1);

    public static TheoryData<string> OtherRequests => ["POST /Bulk", "POST /Users", "GET /Users/{id}"];

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task PostBulk_ThreeOperationsWithoutReservation_HoldsOnePermitAtATimeAndReturnsEach(
        int capacity
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = capacity });
        await using var host = await ScimProviderTestHost.StartAsync(Policy(probe, false), cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        probe.Reset();

        // Act
        var (replyStatus, reply) = await host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, Bulk(id));

        // Assert
        Assert.Equal(HttpStatusCode.OK, replyStatus);
        Assert.Equal(["201", "200", "201"], Statuses(reply));

        // Reading and preparing the request, its three operations and the release of the result enter in turn.
        Assert.Equal(6, probe.Entries);
        Assert.Equal(0, probe.Attempts);
        Assert.Equal(1, probe.Peak);
        Assert.Equal(0, probe.Held);
    }

    [Fact]
    public async Task PostBulk_ReservedWithOnePermit_CompletesUnderASingleEntry()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = 1 });
        await using var host = await ScimProviderTestHost.StartAsync(Policy(probe, true), cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        probe.Reset();

        // Act
        var (replyStatus, reply) = await host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, Bulk(id));
        var (entries, attempts, peak, held) = (probe.Entries, probe.Attempts, probe.Peak, probe.Held);
        var (changedStatus, changed) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, replyStatus);
        Assert.Equal(HttpStatusCode.OK, changedStatus);
        Assert.Equal(["201", "200", "201"], Statuses(reply));
        Assert.Equal(1, entries);
        Assert.Equal(0, attempts);
        Assert.Equal(1, peak);
        Assert.Equal(0, held);
        Assert.Equal(
            "changed",
            changed
                .GetProperty("userName")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(OtherRequests))]
    public async Task Request_WhileAReservedBulkHoldsTheOnlyPermit_Returns503WithoutEffect(
        string request
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = 1 });
        var policy = Policy(probe, true);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        var (working, proceed) = PauseTheFirstPatch(policy);
        var running = host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, Bulk(id));
        await ScimAdmissionProbe.ReachedAsync(working.WaitAsync(cancellationToken), running);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        using var rejected = await SendAsync(host, request, id, cancellationToken);
        var text = await rejected.Content.ReadAsStringAsync(cancellationToken);
        var journalWhileRejected = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var heldWhileRejected = probe.Held;
        proceed.SetResult();
        var (replyStatus, reply) = await running;
        var (secondStatus, second) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22second%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, replyStatus);
        Assert.Equal(HttpStatusCode.OK, secondStatus);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, rejected.StatusCode);
        Assert.False(rejected.Headers.Contains("Retry-After"));
        AssertOccupied(text);
        Assert.Equal(1, heldWhileRejected);
        Assert.Equal(journal, journalWhileRejected);
        Assert.Equal(
            0,
            second
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(["201", "200", "201"], Statuses(reply));
    }

    [Theory]
    [MemberData(nameof(OtherRequests))]
    public async Task Request_AfterAReservedBulkCompleted_IsProcessed(
        string request
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = 1 });
        await using var host = await ScimProviderTestHost.StartAsync(Policy(probe, true), cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        _ = await host.ReadAsync(HttpMethod.Post, "/Bulk", HttpStatusCode.OK, cancellationToken, Bulk(id));

        // Act
        using var response = await SendAsync(host, request, id, cancellationToken);

        // Assert
        Assert.True(
            (int)response.StatusCode is 200 or 201,
            $"{request}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(cancellationToken)}");

        Assert.Equal(0, probe.Held);
    }

    [Theory]
    [InlineData(2, new[] { "201", "503", "503", "424" })]
    [InlineData(3, new[] { "201", "503", "503", "201" })]
    public async Task PostBulk_CapacityMissingForTwoOperations_CountsEachRejectionTowardsFailOnErrors(
        int failOnErrors,
        string[] statuses
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = 1 });
        await using var host = await ScimProviderTestHost.StartAsync(Policy(probe, false), cancellationToken);
        var existing = await host.CreateUserAsync("existing", cancellationToken);
        var id = Assert.IsType<string>(
            existing
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        IScimAdmissionLease? other = null;

        // Reading and preparing the request are entries 1 and 2; its operations follow from entry 3.
        probe.BeforeEntry = entry =>
        {
            if (entry == 4)
            {
                other = probe.Budget.TryEnter(ScimAdmissionUse.Request);
            }
            else if (entry == 6)
            {
                other?.Dispose();
            }

            return Task.CompletedTask;
        };

        var body = $$$"""
            {"schemas":["{{{BulkSchema}}}"],"failOnErrors":{{{failOnErrors}}},
            "Operations":[{{{Create("one", "created")}}},{{{Rename(id, "changed")}}},{{{Rename(id, "again")}}},
            {{{Create("two", "later")}}}]}
            """;

        probe.Reset();

        // Act
        var (replyStatus, reply) = await host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, body);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
        var journalAfter = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var (laterStatus, later) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22later%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, replyStatus);
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.OK, laterStatus);
        var operations = reply
            .GetProperty("Operations")
            .EnumerateArray()
            .ToArray();

        var applied = statuses.Count(status => status == "201");
        Assert.Equal(statuses, Statuses(reply));
        Assert.NotNull(other);
        Assert.All(
            operations[1..3],
            operation =>
            {
                Assert.Equal(
                    "PATCH",
                    operation
                        .GetProperty("method")
                        .GetString());

                AssertOccupied(
                    operation
                        .GetProperty("response")
                        .GetRawText());
            });

        Assert.Equal(
            "one",
            operations[0]
                .GetProperty("bulkId")
                .GetString());

        Assert.Equal(Version(existing), Version(after));
        Assert.Equal(
            "existing",
            after
                .GetProperty("userName")
                .GetString());

        Assert.Equal(journal + applied, journalAfter);
        Assert.Equal(
            applied - 1,
            later
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task PostBulk_ReservedAndWaiting_OccupiesOneQueuePlace()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new ScimAdmissionProbe(
            new ScimAdmissionOptions
            {
                Capacity = 1,
                AllowWaiting = true,
                QueueCapacity = 2,
                MaximumWait = s_longWait,
            });

        await using var host = await ScimProviderTestHost.StartAsync(Policy(probe, true), cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        var holder = await probe.Budget.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        probe.Reset();

        // Act
        var running = host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, Bulk(id));
        await ScimAdmissionProbe.ReachedAsync(probe.QueuedAsync(cancellationToken), running);
        var heldWhileWaiting = probe.Held;
        var second = probe
            .Budget
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        var thirdError = await Record.ExceptionAsync(async ()
            => await probe.Budget.EnterAsync(ScimAdmissionUse.Request, cancellationToken));

        var secondQueued = !second.IsCompleted;
        holder?.Dispose();
        var (replyStatus, reply) = await running;
        await using var next = await second;

        // Assert
        Assert.Equal(HttpStatusCode.OK, replyStatus);
        var third = Assert.IsType<ScimProtocolException>(thirdError);
        Assert.NotNull(holder);
        Assert.Equal(0, heldWhileWaiting);
        Assert.True(secondQueued);
        Assert.Equal(503, third.Status);
        Assert.Null(third.ScimType);
        Assert.Equal(Occupied, third.Message);
        Assert.Equal(["201", "200", "201"], Statuses(reply));
        Assert.Equal(1, probe.Entries);
        Assert.Equal(1, probe.Waited);
        Assert.Equal(1, probe.Peak);
    }

    [Fact]
    public async Task PostBulk_LaterOperationReferencesACreateRefusedForCapacity_FailsTheReferenceAndRunsTheRest()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = 1 });
        await using var host = await ScimProviderTestHost.StartAsync(Policy(probe, false), cancellationToken);
        IScimAdmissionLease? other = null;

        // Reading and preparing the request are entries 1 and 2; its operations follow from entry 3.
        probe.BeforeEntry = entry =>
        {
            if (entry == 3)
            {
                other = probe.Budget.TryEnter(ScimAdmissionUse.Request);
            }
            else if (entry == 4)
            {
                other?.Dispose();
            }

            return Task.CompletedTask;
        };

        var body = $$$"""
            {"schemas":["{{{BulkSchema}}}"],
            "Operations":[{{{Create("one", "refused")}}},{{{Rename("bulkId:one", "changed")}}},
            {{{Create("two", "later")}}}]}
            """;

        probe.Reset();

        // Act
        var (status, reply) = await host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, body);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["503", "400", "201"], Statuses(reply));
    }

    [Fact]
    public async Task PostBulk_TwoOperationsWaitInTurnWithoutReservation_EachOccupiesItsOwnQueuePlace()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new ScimAdmissionProbe(
            new ScimAdmissionOptions
            {
                Capacity = 1,
                AllowWaiting = true,
                QueueCapacity = 1,
                MaximumWait = s_longWait,
            });

        await using var host = await ScimProviderTestHost.StartAsync(Policy(probe, false), cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        var occupation = new Occupation();

        // Reading and preparing the request are entries 1 and 2; its second operation is entry 4. The rejected
        // requests enter as well, so the third operation is recognized by the test arming the entry after them.
        probe.BeforeEntry = entry =>
        {
            if (entry == 4
                || occupation.Disarm())
            {
                occupation.Hold(probe.Budget.TryEnter(ScimAdmissionUse.Request));
            }

            return Task.CompletedTask;
        };

        probe.Reset();
        List<(HttpStatusCode Status, string Text)> rejections = [];

        // Act
        var running = host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, Bulk(id));
        for (var waiting = 0; waiting < 2; waiting++)
        {
            await ScimAdmissionProbe.ReachedAsync(probe.QueuedAsync(cancellationToken), running);
            using var rejected = await SendAsync(host, "POST /Users", id, cancellationToken);
            rejections.Add((rejected.StatusCode, await rejected.Content.ReadAsStringAsync(cancellationToken)));
            occupation.Arm(waiting == 0);
            occupation.Release();
        }

        var (replyStatus, reply) = await running;
        var (secondStatus, second) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22second%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, replyStatus);
        Assert.Equal(HttpStatusCode.OK, secondStatus);
        Assert.Equal(2, rejections.Count);
        Assert.All(
            rejections,
            rejection =>
            {
                Assert.Equal(HttpStatusCode.ServiceUnavailable, rejection.Status);
                AssertOccupied(rejection.Text);
            });

        Assert.Equal(["201", "200", "201"], Statuses(reply));
        Assert.Equal(2, probe.Waited);
        Assert.Equal(
            0,
            second
                .GetProperty("totalResults")
                .GetInt32());
    }
}
