using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    [Fact]
    public async Task Search_CallerDisconnectsDuringTheDatabaseSearch_KeepsTheChargedUnit()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var stall = new SearchStall();
        var ended = new RequestEnd();
        var host = await StartAsync(
            OneClientUnitPerHour(),
            services =>
            {
                services.AddSingleton<IStartupFilter>(ended);
                services.ConfigureDbContext<HostDb>(db => db.AddInterceptors(stall));
            },
            cancellationToken);

        stall.IsArmed = true;
        await DisconnectAsync(host, stall.Entered, ended, cancellationToken);
        stall.IsArmed = false;

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_CallerDisconnectsBeforeTheSearchUnderAnApprovedCorrection_KeepsTheChargedUnit()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = new StalledAdmission();
        var ended = new RequestEnd();
        var host = await StartAsync(
            OneClientUnitPerHour() with { CorrectBeforeExecution = (_, _) => true },
            services =>
            {
                services.AddSingleton<IStartupFilter>(ended);
                services.AddSingleton<IScimAdmissionCoordinator>(admission);
            },
            cancellationToken);

        await DisconnectAsync(host, admission.Entered, ended, cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("b")]
    public async Task Search_ProvenPreWorkFailureOfACombinedChargeWasCorrected_RestoresBothBudgets(
        string next
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var work = new AdmissionFailure { Refuse = true };
        var host = await StartAsync(
            new ScimSearchRateOptions
            {
                Client = new ScimSearchRateBudget(1, 1, TimeSpan.FromDays(1)),
                Aggregate = new ScimSearchRateBudget(1, 1, TimeSpan.FromDays(1)),
                CorrectBeforeExecution = (_, error) => error is ProvenCapacityFailure,
            },
            services => services.AddSingleton<IScimAdmissionCoordinator>(work),
            cancellationToken);

        await GetAsync(host, Users, "a", cancellationToken);
        work.Refuse = false;

        // Act
        var reply = await GetAsync(host, Users, next, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    /// <summary>Drops one search once it has reached the given point, and waits until the host has ended it.</summary>
    private static async Task DisconnectAsync(
        HttpClient host,
        Task reached,
        RequestEnd ended,
        CancellationToken cancellationToken
    )
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var dropped = GetAsync(host, Users, "a", cancel.Token);
        await reached.WaitAsync(cancellationToken);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dropped);
        await ended.Reached.WaitAsync(cancellationToken);
    }

    /// <summary>Completes when the host has ended its first request, including all work after a disconnect.</summary>
    private sealed class RequestEnd : IStartupFilter
    {
        private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task Reached => _ended.Task;

        public Action<IApplicationBuilder> Configure(
            Action<IApplicationBuilder> next
        ) => app =>
        {
            app.Use(async (context, run) =>
            {
                try
                {
                    await run(context);
                }
                finally
                {
                    _ended.TrySetResult();
                }
            });

            next(app);
        };
    }

    /// <summary>Holds the first database command of a search until its caller is gone.</summary>
    private sealed class SearchStall : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal volatile bool IsArmed;

        internal Task Entered => _entered.Task;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            // WHY: The accounting exchange must commit first; the search work starts with the next table.
            if (IsArmed && !command.CommandText.Contains("ScimSearchRateState", StringComparison.Ordinal))
            {
                _entered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            return result;
        }
    }

    /// <summary>Holds the first caller until it is cancelled and admits every later one.</summary>
    private sealed class StalledAdmission : IScimAdmissionCoordinator
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task Entered => _entered.Task;

        public async ValueTask<IScimAdmissionLease> EnterAsync(
            ScimAdmissionUse use,
            CancellationToken cancellationToken
        )
        {
            if (_entered.TrySetResult())
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            return new Lease();
        }

        public ValueTask<IScimAdmissionLease?> TryEnterAsync(
            ScimAdmissionUse use,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<IScimAdmissionLease?>(new Lease());
    }
}
