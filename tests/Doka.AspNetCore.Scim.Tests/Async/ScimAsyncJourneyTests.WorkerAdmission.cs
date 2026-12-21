using System.Globalization;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private static readonly string[] s_earlierUsers = Enumerable
        .Range(0, 32)
        .Select(index => "earlier-" + index.ToString(CultureInfo.InvariantCulture))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    [Fact]
    public async Task Worker_WhileTheOnlyAdmissionSlotIsTaken_ReadsNoProtectedRequest()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _ = await QueueEarlierPageAndLaterUserAsync(cancellationToken);

        // Act
        var worker = await RunBusyWorkerAsync(cancellationToken);

        // Assert
        Assert.Equal(0, worker.ProtectedReadsWhileBusy);
    }

    [Fact]
    public async Task GetAsyncResult_LaterUserBehindAnUnrestorablePage_Completes201()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var queued = await QueueEarlierPageAndLaterUserAsync(cancellationToken);
        await RunBusyWorkerAsync(cancellationToken);

        // Act
        var token = await ResultAsync("AsyncResults/" + queued.LaterTransaction, cancellationToken);

        // Assert
        var claims = await ScimSetCodec.VerifyAsync(token, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            queued.LaterTransaction,
            claims
                .GetProperty("txn")
                .GetString());

        Assert.Equal(
            "201",
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task GetAsyncResult_LaterUserBehindAnUnrestorablePage_CommitsOnlyTheLaterUserAfterReadingRequests()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var queued = await QueueEarlierPageAndLaterUserAsync(cancellationToken);
        var worker = await RunBusyWorkerAsync(cancellationToken);

        // Act
        await ResultAsync("AsyncResults/" + queued.LaterTransaction, cancellationToken);

        // Assert
        await using var di = App.Services.CreateAsyncScope();
        Assert.Equal(
            "later",
            await di
                .ServiceProvider
                .GetRequiredService<Host>()
                .Set<ScimUser>()
                .Select(user => user.UserName)
                .SingleAsync(cancellationToken));

        Assert.True(Volatile.Read(ref worker.Observer.ProtectedReads) > 0);
    }

    [Fact]
    public async Task Worker_UnrestorableEarlierPage_ConfirmsTheDenialOfEveryEarlierPart()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var queued = await QueueEarlierPageAndLaterUserAsync(cancellationToken);
        var worker = await RunBusyWorkerAsync(cancellationToken);

        // Act
        await ResultAsync("AsyncResults/" + queued.LaterTransaction, cancellationToken);

        // Assert
        Assert.Equal(
            Enumerable
                .Range(0, s_earlierUsers.Length)
                .Select(index => ScimSecurityEvents.BulkTransaction(queued.Directory, index))
                .Order(StringComparer.Ordinal),
            worker.AsyncAuthority.EarlierTransactions.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Worker_EarlierPageRestorableAgain_CommitsAndJournalsEveryUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var queued = await QueueEarlierPageAndLaterUserAsync(cancellationToken);
        var worker = await RunBusyWorkerAsync(cancellationToken);
        await ResultAsync("AsyncResults/" + queued.LaterTransaction, cancellationToken);

        // Act
        worker.AsyncAuthority.ReleaseEarlier = true;
        await WaitForSucceededOperationsAsync(s_earlierUsers.Length + 1, cancellationToken);

        // Assert
        await using var di = App.Services.CreateAsyncScope();
        var db = di.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            s_earlierUsers
                .Append("later")
                .Order(StringComparer.Ordinal),
            (await db
                .Set<ScimUser>()
                .Select(user => user.UserName)
                .ToListAsync(cancellationToken)).Order(StringComparer.Ordinal));

        Assert.Equal(
            s_earlierUsers.Length + 1,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    /// <summary>
    /// Queues a 32-user bulk for the "earlier" actor and then one deferred user for the original actor.
    /// </summary>
    private async Task<QueuedWorkerPage> QueueEarlierPageAndLaterUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var batch = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(
                JsonSerializer.Serialize(
                    new
                    {
                        schemas = s_bulkSchema,
                        Operations = s_earlierUsers.Select(name => new
                        {
                            method = "POST",
                            path = "/Users",
                            bulkId = name,
                            data = new
                            {
                                schemas = new[] { ScimIdentityResourceTypes.User.BaseSchema.Id },
                                userName = name,
                            },
                        }),
                    }))
            {
                Async = true,
                Actor = "earlier",
            },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, batch.StatusCode);
        using var later = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(
                """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"later"}
                """) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, later.StatusCode);

        return new QueuedWorkerPage(
            batch
                .Headers
                .GetValues("Set-Txn")
                .Single(),
            later
                .Headers
                .GetValues("Set-Txn")
                .Single());
    }

    /// <summary>
    /// Restarts while the only admission slot is held and the "earlier" actor cannot be restored, lets the worker run
    /// its maintenance cycles, and then frees the slot; returns the protected reads counted while the slot was held.
    /// </summary>
    private async Task<BusyWorker> RunBusyWorkerAsync(
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        var observer = new PendingWorkerSql();
        var admission = new ScimLocalAdmission(
            new ScimAdmissionOptions
            {
                Capacity = 1,
                AllowWaiting = true,

                // WHY: A read queued behind the worker must outlast a slow machine; only a defect ends this wait.
                MaximumWait = s_admissionWait,
            },
            TimeProvider.System);

        var authority = new PendingWorkerAuthority(_authority);
        _authority.CanRun = true;
        await using (await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken))
        {
            await StartAsync(
                new AsyncHostOptions
                {
                    Configure = builder =>
                    {
                        builder.Services.AddSingleton<IScimAdmissionCoordinator>(admission);
                        builder.Services.AddSingleton<IScimAsyncAuthority>(authority);
                        builder.Services.AddDbContext<Host>(options => options.AddInterceptors(observer));
                    },
                },
                cancellationToken);

            await observer.MaintenanceCycles.Task.WaitAsync(cancellationToken);

            return new BusyWorker(authority, observer, Volatile.Read(ref observer.ProtectedReads));
        }
    }

    private async Task WaitForSucceededOperationsAsync(
        int count,
        CancellationToken cancellationToken
    )
    {
        await using var di = App.Services.CreateAsyncScope();
        var succeeded = di
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimAsyncOperation>()
            .Where(row => EF.Property<int?>(row, "Status") == 201);

        while (await succeeded.CountAsync(cancellationToken) < count)
        {
            await Task.Delay(20, cancellationToken);
        }
    }

    private sealed record QueuedWorkerPage(
        string Directory,
        string LaterTransaction
    );

    private sealed record BusyWorker(
        PendingWorkerAuthority AsyncAuthority,
        PendingWorkerSql Observer,
        int ProtectedReadsWhileBusy
    );

    private sealed class PendingWorkerAuthority : IScimAsyncAuthority
    {
        private readonly Authority _host;

        internal volatile bool ReleaseEarlier;

        public PendingWorkerAuthority(
            Authority host
        )
        {
            _host = host;
        }

        internal ConcurrentDictionary<string, bool> EarlierTransactions { get; } = new(StringComparer.Ordinal);

        public Task<ClaimsPrincipal?> RestoreAsync(
            ScimProvisioningScope scope,
            CancellationToken cancellationToken
        ) => !ReleaseEarlier && scope.ActorId == "earlier"
            ? Task.FromResult<ClaimsPrincipal?>(null)
            : _host.RestoreAsync(scope, cancellationToken);

        public Task<ScimProvisioningScope?> IdentifyAsync(
            ClaimsPrincipal caller,
            CancellationToken cancellationToken
        ) => _host.IdentifyAsync(caller, cancellationToken);

        public Task<ScimAsyncGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string resourceType,
            string method,
            string? resourceId,
            bool historicalResult,
            CancellationToken cancellationToken
        ) => _host.ResolveAsync(caller, resourceType, method, resourceId, historicalResult, cancellationToken);

        public Task<ScimAsyncGrant?> ConfirmExecutionDenialAsync(
            ScimProvisioningScope owner,
            string resourceType,
            string method,
            string subjectId,
            string transactionId,
            CancellationToken cancellationToken
        )
        {
            if (owner.ActorId == "earlier")
            {
                EarlierTransactions.TryAdd(transactionId, true);
            }

            return Task.FromResult<ScimAsyncGrant?>(null);
        }
    }

    private sealed class PendingWorkerSql : DbCommandInterceptor
    {
        internal int ProtectedReads;
        private int _maintenance;

        internal TaskCompletionSource MaintenanceCycles { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.StartsWith("SELECT", StringComparison.Ordinal)
                && command.CommandText.Contains("Async_ScimAsyncOperations", StringComparison.Ordinal)
                && (command.CommandText.Contains(".\"Request\"", StringComparison.Ordinal)
                    || command.CommandText.Contains(".\"SensitiveBody\"", StringComparison.Ordinal)))
            {
                Interlocked.Increment(ref ProtectedReads);
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.StartsWith("UPDATE", StringComparison.Ordinal)
                && command.CommandText.Contains("Async_ScimAsyncOperations", StringComparison.Ordinal)
                && command.CommandText.Contains("SET \"SensitiveBody\" = NULL", StringComparison.Ordinal)
                && Interlocked.Increment(ref _maintenance) == 3)
            {
                MaintenanceCycles.TrySetResult();
            }

            return ValueTask.FromResult(result);
        }
    }
}
