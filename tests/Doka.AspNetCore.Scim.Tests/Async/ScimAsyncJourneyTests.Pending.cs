using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string WaitBudgetUser = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"wait-budget"}
        """;

    public static TheoryData<bool, bool, string> PendingReadCases { get; } = new()
    {
        { false, false, "GET" },
        { false, false, "HEAD" },
        { false, true, "GET" },
        { false, true, "HEAD" },
        { true, false, "GET" },
        { true, false, "HEAD" },
        { true, true, "GET" },
        { true, true, "HEAD" },
    };

    [Fact]
    public async Task PostUser_WaitedWithOneAdmissionSlot_CreatesWithinTheResultReadDeadline()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOneAdmissionSlotAsync(false, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(WaitBudgetUser)
            {
                Async = true,
                Wait = 10,
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task PostUser_WaitedPastTheResultReadDeadline_Returns503WithoutDisclosingTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOneAdmissionSlotAsync(true, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(WaitBudgetUser)
            {
                Async = true,
                Wait = 10,
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Null(response.Headers.ETag);
        Assert.DoesNotContain(
            "wait-budget",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostUser_WaitedWithOneAdmissionSlot_CommitsTheUserAndItsReadableCompletion(
        bool expire
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOneAdmissionSlotAsync(expire, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(WaitBudgetUser)
            {
                Async = true,
                Wait = 10,
            },
            cancellationToken);

        // Assert
        await using var di = App.Services.CreateAsyncScope();
        var db = di.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            1,
            await db
                .Set<ScimUser>()
                .CountAsync(cancellationToken));

        var txn = await db
            .Set<ScimAsyncOperation>()
            .Select(row => EF.Property<string>(row, "TransactionId"))
            .SingleAsync(cancellationToken);

        using var completion = await SendAsync(HttpMethod.Get, "AsyncResults/" + txn, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, completion.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetAsyncResult_AdmissionWaitEnds_Returns503WithoutTransactionOrValidator(
        bool directory
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var gate = await RestartWithHeldResultAdmissionAsync(directory, cancellationToken);

        // Act
        using var full = await ReadBehindTheHeldSlotAsync(gate, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, full.StatusCode);
        Assert.False(full.Headers.Contains("Set-Txn"));
        Assert.Null(full.Headers.ETag);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetAsyncResult_ReadDeadlinePassesBeforeTheGrant_Returns503WithoutTransactionOrValidator(
        bool directory
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var gate = await RestartWithHeldResultAdmissionAsync(directory, cancellationToken);
        _authority.BeforeHistoricalGrant = _ => gate.Clock.Advance(ScimTestBudget.Exceeded);

        // Act
        using var expired = await SendAsync(HttpMethod.Get, gate.Route, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, expired.StatusCode);
        Assert.False(expired.Headers.Contains("Set-Txn"));
        Assert.Null(expired.Headers.ETag);
    }

    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.Accepted)]
    public async Task GetAsyncResult_AfterAFullQueueAndAnExpiredRead_AnswersTheNextRead(
        bool directory,
        HttpStatusCode status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var gate = await RestartWithHeldResultAdmissionAsync(directory, cancellationToken);
        using var full = await ReadBehindTheHeldSlotAsync(gate, cancellationToken);
        RequireOutcome(HttpStatusCode.ServiceUnavailable, full.StatusCode);
        _authority.BeforeHistoricalGrant = _ => gate.Clock.Advance(ScimTestBudget.Exceeded);
        using var expired = await SendAsync(HttpMethod.Get, gate.Route, cancellationToken);
        RequireOutcome(HttpStatusCode.ServiceUnavailable, expired.StatusCode);

        // Act
        using var recovered = await SendAsync(HttpMethod.Get, gate.Route, cancellationToken);

        // Assert
        Assert.Equal(status, recovered.StatusCode);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    public async Task ReadBulkDirectory_DirectoryRightRevokedDuringSelection_Returns404WithoutValidatorOrLinks(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var directory = await AcceptRevocableDirectoryAsync(true, cancellationToken);

        // Act
        using var response = await SendAsync(
            new HttpMethod(method),
            directory.Path,
            new AsyncSend { NoneMatch = directory.Tag },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Txn"));
        Assert.Null(response.Headers.ETag);
        Assert.DoesNotContain(
            "linkset",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    public async Task ReadBulkDirectory_ChildRevokedDuringSelection_Returns200UnderANewValidator(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var directory = await AcceptRevocableDirectoryAsync(false, cancellationToken);

        // Act
        using var response = await SendAsync(
            new HttpMethod(method),
            directory.Path,
            new AsyncSend { NoneMatch = directory.Tag },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Txn"));
        Assert.NotEqual(directory.Tag, response.Headers.ETag?.ToString());
    }

    [Fact]
    public async Task GetBulkDirectory_ChildRevokedDuringSelection_ListsOnlyTheStillVisibleChild()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var directory = await AcceptRevocableDirectoryAsync(false, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            directory.Path,
            new AsyncSend { NoneMatch = directory.Tag },
            cancellationToken);

        // Assert
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        Assert.Equal(
            1,
            Assert.Single(ScimCompletionDirectory.Read(document.RootElement, directory.Location, directory.Txn))
                .Key);
    }

    [Fact]
    public async Task HeadBulkDirectory_ChildRevokedDuringSelection_Returns200WithAnotherValidator()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var directory = await AcceptRevocableDirectoryAsync(false, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Head,
            directory.Path,
            new AsyncSend { NoneMatch = directory.Tag },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/linkset+json", response.Content.Headers.ContentType?.MediaType);
        Assert.NotNull(response.Headers.ETag);
        Assert.NotEqual(directory.Tag, response.Headers.ETag.ToString());
    }

    [Fact]
    public async Task HeadBulkDirectory_RawConnection_SendsNoByteAfterTheHeaders()
    {
        // Arrange
        // WHY: HttpClient never shows a body after HEAD, so only the connection itself proves that none was sent.
        var cancellationToken = TestContext.Current.CancellationToken;
        var directory = await AcceptRevocableDirectoryAsync(false, cancellationToken);

        // Act
        var (status, body) = await ScimRawExchange.SendAsync(
            Assert.IsType<Uri>(Client.BaseAddress, exactMatch: false),
            "HEAD",
            "/scim/" + directory.Path,
            null,
            cancellationToken,
            "X-Actor: original\r\n");

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(JsonValueKind.Undefined, body.ValueKind);
    }

    [Theory]
    [InlineData(false, "GET")]
    [InlineData(false, "HEAD")]
    [InlineData(true, "GET")]
    [InlineData(true, "HEAD")]
    public async Task ReadPendingResult_NotConcealed_Returns202WithTheOriginalTransactionAndNoBody(
        bool bulk,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var pending = await AcceptPendingResultAsync(bulk, false, cancellationToken);

        // Act
        using var response = await SendAsync(new HttpMethod(method), pending.Route, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(pending.Transaction, Assert.Single(response.Headers.GetValues("Set-Txn")));
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    [Theory]
    [InlineData(false, "GET")]
    [InlineData(false, "HEAD")]
    [InlineData(true, "GET")]
    [InlineData(true, "HEAD")]
    public async Task ReadPendingResult_Concealed_Returns404WithoutTransaction(
        bool bulk,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var pending = await AcceptPendingResultAsync(bulk, true, cancellationToken);

        // Act
        using var response = await SendAsync(new HttpMethod(method), pending.Route, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Txn"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetPendingResult_Concealed_ReturnsAScim404Error(
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var pending = await AcceptPendingResultAsync(bulk, true, cancellationToken);

        // Act
        using var response = await SendAsync(HttpMethod.Get, pending.Route, cancellationToken);

        // Assert
        Assert.Equal(
            "404",
            (await ReadAsync(response, cancellationToken))
            .GetProperty("status")
            .GetString());
    }

    [Theory]
    [MemberData(nameof(PendingReadCases))]
    public async Task ReadPendingResult_AnyConcealment_IsNotStoredAndCarriesNoLocationOrPreference(
        bool bulk,
        bool conceal,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var pending = await AcceptPendingResultAsync(bulk, conceal, cancellationToken);

        // Act
        using var response = await SendAsync(new HttpMethod(method), pending.Route, cancellationToken);

        // Assert
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Null(response.Headers.Location);
        Assert.False(response.Headers.Contains("Preference-Applied"));
    }

    [Theory]
    [MemberData(nameof(PendingReadCases))]
    public async Task ReadPendingResult_AnotherActor_Returns404WithoutTransaction(
        bool bulk,
        bool conceal,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var pending = await AcceptPendingResultAsync(bulk, conceal, cancellationToken);

        // Act
        using var hidden = await SendAsync(
            new HttpMethod(method),
            pending.Route,
            new AsyncSend { Actor = "other" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Assert.False(hidden.Headers.Contains("Set-Txn"));
    }

    private async Task RestartWithOneAdmissionSlotAsync(
        bool expire,
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        var clock = new RequestClock();
        var admission = new ScimLocalAdmission(
            new ScimAdmissionOptions
            {
                Capacity = 1,
                AllowWaiting = true,
            },
            clock);

        await StartAsync(
            new AsyncHostOptions
            {
                Clock = clock,
                Configure = builder => builder.Services.AddSingleton<IScimAdmissionCoordinator>(admission),
            },
            cancellationToken);

        _authority.CanRun = true;
        if (expire)
        {
            _authority.BeforeHistoricalGrant = _ => clock.Advance(ScimTestBudget.Exceeded);
        }
    }

    private async Task<HeldResultAdmission> RestartWithHeldResultAdmissionAsync(
        bool directory,
        CancellationToken cancellationToken
    )
    {
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(
                """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
                    {"method":"DELETE","path":"/Users/first"}]}
                """) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, accepted.StatusCode);
        var route = "AsyncResults/"
            + accepted
                .Headers
                .GetValues("Set-Txn")
                .Single()
            + (directory
                ? string.Empty
                : "/0");

        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        var clock = new RequestClock();

        // WHY: The queue runs on a clock of its own, so that only the jump in the read ends a wait and a read queued
        // behind the worker outlasts a slow machine.
        var queueClock = new ScimJumpClock();
        var admission = new ScimLocalAdmission(
            new ScimAdmissionOptions
            {
                Capacity = 1,
                AllowWaiting = true,
                MaximumWait = s_admissionWait,
            },
            queueClock);

        await StartAsync(
            new AsyncHostOptions
            {
                Clock = clock,
                Configure = builder => builder.Services.AddSingleton<IScimAdmissionCoordinator>(admission),
            },
            cancellationToken);

        return new HeldResultAdmission(route, clock, queueClock, admission);
    }

    /// <summary>Holds the only admission slot, queues a result read behind it and ends its wait.</summary>
    private async Task<HttpResponseMessage> ReadBehindTheHeldSlotAsync(
        HeldResultAdmission gate,
        CancellationToken cancellationToken
    )
    {
        await using (await gate.Admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken))
        {
            var reading = SendAsync(HttpMethod.Get, gate.Route, cancellationToken);

            // WHY: The read joins the queue at its own pace; it cannot complete before the wait is ended here.
            while (gate.Admission.GetSnapshot() is { Waiting: 0 })
            {
                await Task.Delay(10, cancellationToken);
            }

            gate.QueueClock.Jump(s_admissionWait);

            return await reading;
        }
    }

    /// <summary>
    /// Accepts a two-part deferred bulk, reads its directory once, and makes the read of the second child revoke
    /// either the directory right or the first child during the next selection.
    /// </summary>
    private async Task<RevocableDirectory> AcceptRevocableDirectoryAsync(
        bool revokeDirectory,
        CancellationToken cancellationToken
    )
    {
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(
                """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
                    {"method":"DELETE","path":"/Users/first"},{"method":"DELETE","path":"/Users/second"}]}
                """) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, accepted.StatusCode);
        var txn = accepted
            .Headers
            .GetValues("Set-Txn")
            .Single();

        var path = "AsyncResults/" + txn;
        using var original = await SendAsync(HttpMethod.Get, path, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, original.StatusCode);
        var firstAllowed = true;
        _authority.CanReadHistoricalSubject = subject =>
        {
            if (subject == "second")
            {
                if (revokeDirectory)
                {
                    _authority.CanReadDirectory = false;
                }
                else
                {
                    firstAllowed = false;
                }
            }

            return subject != "first" || firstAllowed;
        };

        return new RevocableDirectory(
            txn,
            path,
            Assert
                .IsType<EntityTagHeaderValue>(original.Headers.ETag, exactMatch: false)
                .ToString(),
            DirectoryOf(accepted));
    }

    private async Task<PendingResult> AcceptPendingResultAsync(
        bool bulk,
        bool conceal,
        CancellationToken cancellationToken
    )
    {
        using var accepted = bulk
            ? await SendAsync(
                HttpMethod.Post,
                "Bulk",
                new AsyncSend(
                    """
                    {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
                        {"method":"DELETE","path":"/Users/a"},{"method":"DELETE","path":"/Users/b"}]}
                    """) { Async = true },
                cancellationToken)
            : await SendAsync(
                HttpMethod.Post,
                "Users",
                new AsyncSend(
                    """
                    {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"pending"}
                    """) { Async = true },
                cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, accepted.StatusCode);
        var original = accepted
            .Headers
            .GetValues("Set-Txn")
            .Single();

        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder
                    => builder.Services.AddSingleton(new ScimAsyncOptions { ConcealPending = conceal }),
            },
            cancellationToken);

        return bulk
            ? new PendingResult("AsyncResults/" + original + "/1", original + ":1")
            : new PendingResult("AsyncResults/" + original, original);
    }

    private sealed record HeldResultAdmission(
        string Route,
        RequestClock Clock,
        ScimJumpClock QueueClock,
        ScimLocalAdmission Admission
    );

    private sealed record RevocableDirectory(
        string Txn,
        string Path,
        string Tag,
        Uri Location
    );

    private sealed record PendingResult(
        string Route,
        string Transaction
    );
}
