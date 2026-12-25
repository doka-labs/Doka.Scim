using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    private sealed class ProvenCapacityFailure : ScimProtocolException
    {
        public ProvenCapacityFailure() : base(503, null, "Pre-work failure.") { }
    }

    private sealed class AdmissionFailure : IScimAdmissionCoordinator
    {
        internal bool Refuse { get; set; }

        public ValueTask<IScimAdmissionLease> EnterAsync(
            ScimAdmissionUse use,
            CancellationToken cancellationToken
        ) => Refuse
            ? throw new ProvenCapacityFailure()
            : ValueTask.FromResult<IScimAdmissionLease>(new Lease());

        public ValueTask<IScimAdmissionLease?> TryEnterAsync(
            ScimAdmissionUse use,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<IScimAdmissionLease?>(
            Refuse
                ? null
                : new Lease());
    }

    private sealed class Lease : IScimAdmissionLease
    {
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FaultSwitch
    {
        internal int Calls;
        internal bool Fail { get; set; }
        internal bool Ambiguous { get; set; }
        internal Action? AfterExchange { get; set; }
    }

    private sealed class FaultStore : IScimSearchRateStorage
    {
        private readonly FaultSwitch _faults;
        private readonly IScimSearchRateStorage _storage;

        public FaultStore(
            IScimSearchRateStorage storage,
            FaultSwitch faults
        )
        {
            _storage = storage;
            _faults = faults;
        }

        public async Task<T> ExchangeAsync<T>(
            IReadOnlyList<string> partitions,
            Func<IDictionary<string, string?>, T> exchange,
            CancellationToken cancellationToken
        )
        {
            Interlocked.Increment(ref _faults.Calls);
            if (_faults is { Fail: true, Ambiguous: false })
            {
                throw new ScimSearchRateUnavailableException(false);
            }

            var value = await _storage.ExchangeAsync(partitions, exchange, cancellationToken);
            _faults.AfterExchange?.Invoke();

            return _faults.Fail
                ? throw new ScimSearchRateUnavailableException(true)
                : value;
        }
    }

    private sealed class AdmissionLog : ILoggerProvider, ILogger
    {
        internal ConcurrentQueue<string> Entries { get; } = new();

        public bool IsEnabled(
            LogLevel logLevel
        ) => logLevel == LogLevel.Information;

        public IDisposable? BeginScope<TState>(
            TState state
        )
            where TState : notnull => null;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            if (eventId.Id == 1645)
            {
                Entries.Enqueue(formatter(state, exception));
            }
        }

        public ILogger CreateLogger(
            string categoryName
        ) => this;

        public void Dispose() { }
    }

    private sealed class HostDb : DbContext
    {
        public HostDb(
            DbContextOptions<HostDb> options
        ) : base(options) { }
    }

    private sealed class Clock : TimeProvider
    {
        private long _elapsed;
        private long _ticks = DateTimeOffset.UnixEpoch.UtcTicks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

        public override long GetTimestamp() => Interlocked.Read(ref _elapsed);

        /// <summary>Sets the wall clock without any time passing.</summary>
        internal void SetWallClock(
            TimeSpan by
        ) => Interlocked.Add(ref _ticks, by.Ticks);

        internal void Advance(
            TimeSpan by
        )
        {
            Interlocked.Add(ref _elapsed, by.Ticks);
            Interlocked.Add(ref _ticks, by.Ticks);
        }
    }

    private sealed class Access : IScimProvisioningAccessResolver
    {
        internal bool PasswordFieldVisible { get; set; } = true;
        internal bool RestrictsExternalIdInUri { get; set; }
        internal ConcurrentDictionary<string, bool> Revoked { get; } = new(StringComparer.Ordinal);

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition type,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        )
        {
            var identity = caller
                .Identity
                ?.Name
                ?.Split('/')[0]
                .Split('.');

            var actor = identity?[0];
            var passwordVisible = type.Name == "User"
                ? PasswordFieldVisible
                : !PasswordFieldVisible;

            return ValueTask.FromResult(
                actor is null || Revoked.ContainsKey(actor)
                    ? null
                    : new ScimProvisioningAccess(
                        new ScimProvisioningScope(
                            identity?.ElementAtOrDefault(1) ?? "tenant",
                            identity?.ElementAtOrDefault(2) ?? "source",
                            actor),
                        new Uri("https://scim.example/scim"),
                        _ => true,
                        (_, field) => field != "password" || passwordVisible,
                        (_, _) => true,
                        new ScimSearchGrant(null, "v1")
                        {
                            RestrictsUriFilter = RestrictsExternalIdInUri
                                ? (path, _) => path.Attribute == "externalId"
                                : null,
                        }));
        }
    }

    private sealed class Authentication : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public Authentication(
            IOptionsMonitor<AuthenticationSchemeOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder
        ) : base(options, logger, encoder) { }

        /// <summary>Names the bearer scheme, which the provider requires of an anonymous caller's answer.</summary>
        protected override Task HandleChallengeAsync(
            AuthenticationProperties properties
        )
        {
            Response.Headers.WWWAuthenticate = "Bearer";
            return base.HandleChallengeAsync(properties);
        }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity(
                [
                    new Claim(
                        ClaimTypes.Name,
                        Request
                            .Headers
                            .Authorization
                            .ToString()[7..]),
                    .. ScimTestTokens.Valid(),
                ],
                Scheme.Name);

            return Task.FromResult(
                AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }

    private sealed class Flag
    {
        internal volatile bool Value;
    }
}
