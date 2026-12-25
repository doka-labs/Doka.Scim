using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    // WHY: An operation that wrongly stays pending answers 202 forever, so the case has to fail by itself.
    private const int AttemptLimit = 60_000;

    private const string SingleWithAPassword = "single";
    private const string BulkWithAPassword = "bulk";
    private const string CycleWithAPassword = "cycle";

    [Theory(Timeout = AttemptLimit)]
    [InlineData(SingleWithAPassword)]
    [InlineData(BulkWithAPassword)]
    [InlineData(CycleWithAPassword)]
    public async Task Worker_PasswordCapacityOccupied_KeepsTheAcceptedWriteAndCompletesItLater(
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var cryptography = new HeldCryptography(cancellationToken);
        var log = await RestartWithFailureAsync(
            services => services.AddSingleton<IScimPasswordCryptography>(cryptography),
            TimeSpan.FromHours(1),
            cancellationToken);

        var occupying = SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(UserWithAPassword("occupying")),
            cancellationToken);

        await cryptography.Entered.WaitAsync(cancellationToken);
        var (target, body) = DeferredWithAPassword(scenario);
        var txn = await AcceptAsync(target, body, cancellationToken);
        var result = "AsyncResults/"
            + txn
            + (scenario == SingleWithAPassword
                ? string.Empty
                : "/0");

        _authority.CanRun = true;

        // Act
        var whileOccupied = await StatusAfterAnAttemptAsync(result, log, cancellationToken);
        cryptography.Release();
        using var occupied = await occupying;
        var completion = await ReadSignedCompletionAsync(result, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, occupied.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, whileOccupied);
        Assert.Equal(
            "201",
            completion
                .GetProperty("status")
                .GetString());

        Assert.True(await HasPasswordAsync("deferred-password", cancellationToken));
    }

    [Fact(Timeout = AttemptLimit)]
    public async Task Worker_LaterBulkPartWhileAnEarlierOneIsUnavailable_WaitsAndCompletesAfterIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var cryptography = new HeldCryptography(cancellationToken);
        var log = await RestartWithFailureAsync(
            services => services.AddSingleton<IScimPasswordCryptography>(cryptography),
            TimeSpan.FromHours(1),
            cancellationToken);

        var occupying = SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(UserWithAPassword("occupying")),
            cancellationToken);

        await cryptography.Entered.WaitAsync(cancellationToken);
        var (target, body) = DeferredWithAPassword(BulkWithAPassword);
        var txn = await AcceptAsync(target, body, cancellationToken);
        _authority.CanRun = true;

        // Act
        await StatusAfterAnAttemptAsync("AsyncResults/" + txn + "/0", log, cancellationToken);
        using var later = await SendAsync(HttpMethod.Get, "AsyncResults/" + txn + "/1", cancellationToken);
        cryptography.Release();
        using var occupied = await occupying;
        var completion = await ReadSignedCompletionAsync("AsyncResults/" + txn + "/1", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, later.StatusCode);
        Assert.Equal(
            "201",
            completion
                .GetProperty("status")
                .GetString());
    }

    [Theory(Timeout = AttemptLimit)]
    [InlineData(SingleWithAPassword)]
    [InlineData(BulkWithAPassword)]
    [InlineData(CycleWithAPassword)]
    public async Task Worker_ProviderErrorThatEnds_CompletesTheAcceptedWrite(
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var save = new FailingSave(new ScimProtocolException(500, null, "The store is broken."));

        var log = await RestartWithFailureAsync(
            services => AddFailure(services, save),
            TimeSpan.FromHours(1),
            cancellationToken);

        var result = await AcceptWithAPasswordAsync(scenario, cancellationToken);

        // Act
        var whileFailing = await StatusAfterAnAttemptAsync(result, log, cancellationToken);
        save.Repair();
        var completion = await ReadSignedCompletionAsync(result, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, whileFailing);
        Assert.Equal("201", CompletionStatus(completion));
    }

    // WHY: RFC 9967 section 2.5.1.2 requires a completion event for each operation, also when its cause never ends.
    [Theory(Timeout = AttemptLimit)]
    [InlineData(SingleWithAPassword, 503)]
    [InlineData(BulkWithAPassword, 503)]
    [InlineData(CycleWithAPassword, 503)]
    [InlineData(SingleWithAPassword, 500)]
    [InlineData(BulkWithAPassword, 500)]
    [InlineData(CycleWithAPassword, 500)]
    public async Task Worker_ProviderErrorBeyondTheRetryLifetime_CompletesWithThatError(
        string scenario,
        int status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var save = new FailingSave(new ScimProtocolException(status, null, "The store is broken."));

        await RestartWithFailureAsync(
            services => AddFailure(services, save),
            TimeSpan.FromMilliseconds(1),
            cancellationToken);

        var result = await AcceptWithAPasswordAsync(scenario, cancellationToken);

        // Act
        var completion = await ReadSignedCompletionAsync(result, cancellationToken);

        // Assert
        Assert.Equal(status.ToString(CultureInfo.InvariantCulture), CompletionStatus(completion));
        Assert.Equal(
            "The store is broken.",
            completion
                .GetProperty("response")
                .GetProperty("detail")
                .GetString());
    }

    [Fact(Timeout = AttemptLimit)]
    public async Task Worker_UnexpectedFailureBeyondTheRetryLifetime_CompletesWith500WithoutItsMessage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var save = new FailingSave(new InvalidOperationException("private-detail"));
        await RestartWithFailureAsync(
            services => AddFailure(services, save),
            TimeSpan.FromMilliseconds(1),
            cancellationToken);

        var result = await AcceptWithAPasswordAsync(SingleWithAPassword, cancellationToken);

        // Act
        var completion = await ReadSignedCompletionAsync(result, cancellationToken);

        // Assert
        Assert.Equal("500", CompletionStatus(completion));
        Assert.DoesNotContain("private-detail", completion.GetRawText(), StringComparison.Ordinal);
    }

    [Fact(Timeout = AttemptLimit)]
    public async Task Worker_CycleEndsBeyondTheRetryLifetime_CompletesEveryPart()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var save = new FailingSave(new ScimProtocolException(503, null, "The store is broken."));

        await RestartWithFailureAsync(
            services => AddFailure(services, save),
            TimeSpan.FromMilliseconds(1),
            cancellationToken);

        var first = await AcceptWithAPasswordAsync(CycleWithAPassword, cancellationToken);
        var directory = first[..^1];

        // Act
        var completions = new[]
        {
            await ReadSignedCompletionAsync(directory + "0", cancellationToken),
            await ReadSignedCompletionAsync(directory + "1", cancellationToken),
            await ReadSignedCompletionAsync(directory + "2", cancellationToken),
        };

        // Assert
        Assert.Equal(["503", "409", "201"], completions.Select(CompletionStatus));
    }

    [Fact(Timeout = AttemptLimit)]
    public async Task Worker_LaterCyclePartFailsBeyondTheRetryLifetime_GivesTheErrorOnlyToThatPart()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithFailureAsync(
            services => services.AddSingleton<IScimPasswordCryptography, BrokenCryptography>(),
            TimeSpan.FromMilliseconds(1),
            cancellationToken);

        var body = CircularBulk.Replace(
            "\"second\"",
            "\"second\",\"password\":\"Capacity-Fixture-2026!\"",
            StringComparison.Ordinal);

        var directory = "AsyncResults/" + await AcceptAsync("Bulk", body, cancellationToken);
        _authority.CanRun = true;

        // Act
        var first = await ReadSignedCompletionAsync(directory + "/0", cancellationToken);
        var second = await ReadSignedCompletionAsync(directory + "/1", cancellationToken);

        // Assert
        Assert.Equal("409", CompletionStatus(first));
        Assert.Equal("503", CompletionStatus(second));
    }

    [Theory(Timeout = AttemptLimit)]
    [InlineData(SingleWithAPassword)]
    [InlineData(BulkWithAPassword)]
    [InlineData(CycleWithAPassword)]
    public async Task Worker_CapabilityMissingDuringExecution_CompletesWith501AtOnce(
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var save = new FailingSave(new ScimProtocolException(501, null, "The store does not support it."));

        await RestartWithFailureAsync(services => AddFailure(services, save), TimeSpan.FromHours(1), cancellationToken);
        var result = await AcceptWithAPasswordAsync(scenario, cancellationToken);

        // Act
        var completion = await ReadSignedCompletionAsync(result, cancellationToken);

        // Assert
        Assert.Equal("501", CompletionStatus(completion));
        Assert.Equal(1, save.Calls);
    }

    private static string? CompletionStatus(
        JsonElement completion
    ) => completion
        .GetProperty("status")
        .GetString();

    private async Task<string> AcceptWithAPasswordAsync(
        string scenario,
        CancellationToken cancellationToken
    )
    {
        var (target, body) = DeferredWithAPassword(scenario);
        var txn = await AcceptAsync(target, body, cancellationToken);
        _authority.CanRun = true;

        return "AsyncResults/"
            + txn
            + (scenario == SingleWithAPassword
                ? string.Empty
                : "/0");
    }

    private static string UserWithAPassword(
        string userName
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{userName}}",
         "password":"Capacity-Fixture-2026!"}
        """;

    private static (string Target, string Body) DeferredWithAPassword(
        string scenario
    ) => scenario switch
    {
        SingleWithAPassword => ("Users", UserWithAPassword("deferred-password")),
        BulkWithAPassword => ("Bulk", $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"POST","path":"/Users","bulkId":"a","data":{{UserWithAPassword("deferred-password")}}
            },
            {"method":"POST","path":"/Users","bulkId":"b","data":{
            "schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"later"}
            }]}
            """),
        _ => ("Bulk",
            CircularBulk.Replace(
                "\"first\"",
                "\"deferred-password\",\"password\":\"Capacity-Fixture-2026!\"",
                StringComparison.Ordinal)),
    };

    /// <summary>Waits until one attempt failed or completed the operation, and reads its status.</summary>
    private async Task<HttpStatusCode> StatusAfterAnAttemptAsync(
        string target,
        ScimTestLog log,
        CancellationToken cancellationToken
    )
    {
        while (true)
        {
            var attempted = log.Entries.Any(entry => entry.Message == UnconfirmedExecution);
            using var response = await SendAsync(HttpMethod.Get, target, cancellationToken);
            if (attempted || response.StatusCode != HttpStatusCode.Accepted)
            {
                return response.StatusCode;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(25), cancellationToken);
        }
    }

    private static void AddFailure(
        IServiceCollection services,
        FailingSave save
    ) => services.ConfigureDbContext<Host>(options => options.AddInterceptors(save));

    private async Task<ScimTestLog> RestartWithFailureAsync(
        Action<IServiceCollection> configure,
        TimeSpan retryLifetime,
        CancellationToken cancellationToken
    )
    {
        var log = new ScimTestLog();
        _authority.CanRun = false;
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder =>
                {
                    configure(builder.Services);
                    AddRetryLifetime(builder.Services, retryLifetime);
                    builder.Logging.AddProvider(log);
                },
            },
            cancellationToken);

        return log;
    }

    /// <summary>Holds the first derivation, and with it the only slot of the host, until the case ends it.</summary>
    private sealed class HeldCryptography : IScimPasswordCryptography, IDisposable
    {
        private readonly CancellationToken _cancellationToken;
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _released = new();

        internal HeldCryptography(
            CancellationToken cancellationToken
        )
        {
            _cancellationToken = cancellationToken;
        }

        internal Task Entered => _entered.Task;

        public void Dispose() => _released.Dispose();

        public void Derive(
            ReadOnlySpan<byte> password,
            ReadOnlySpan<byte> salt,
            int memoryKiB,
            int iterations,
            int lanes,
            Span<byte> tag
        )
        {
            _entered.TrySetResult();
            _released.Wait(_cancellationToken);
            Rfc2898DeriveBytes.Pbkdf2(password, salt, tag, 1, HashAlgorithmName.SHA256);
        }

        internal void Release() => _released.Set();
    }

    /// <summary>Fails every commit of the deferred user with one exception until the case repairs it.</summary>
    private sealed class FailingSave : SaveChangesInterceptor
    {
        private readonly Exception _failure;
        private int _calls;
        private volatile bool _repaired;

        internal FailingSave(
            Exception failure
        )
        {
            _failure = failure;
        }

        internal int Calls => Volatile.Read(ref _calls);

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (eventData.Context is { } context
                && context
                    .ChangeTracker
                    .Entries<ScimUser>()
                    .Any(entry => entry is { State: EntityState.Added, Entity.UserName: "deferred-password" }))
            {
                Interlocked.Increment(ref _calls);
                if (!_repaired)
                {
                    throw _failure;
                }
            }

            return ValueTask.FromResult(result);
        }

        internal void Repair() => _repaired = true;
    }

    /// <summary>Fails every derivation, which the provider reports as HTTP 503.</summary>
    private sealed class BrokenCryptography : IScimPasswordCryptography
    {
        public void Derive(
            ReadOnlySpan<byte> password,
            ReadOnlySpan<byte> salt,
            int memoryKiB,
            int iterations,
            int lanes,
            Span<byte> tag
        ) => throw new InvalidOperationException("The derivation is broken.");
    }
}
