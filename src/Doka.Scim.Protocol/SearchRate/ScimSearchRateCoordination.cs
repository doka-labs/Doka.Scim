namespace Doka.Scim.Protocol.Search;

/// <summary>
///     Charges the shared budgets of one request, and falls back to the bounded instance budget of a qualified
///     emergency while the shared store is unavailable.
/// </summary>
internal static class ScimSearchRateCoordination
{
    /// <summary>Gets the limiter that charges the budgets directly, for channels that bring no limiter.</summary>
    internal static IScimSearchRateLimiter Direct { get; } = new DirectLimiter();

    /// <summary>Charges the given number of permits and returns whether they were acquired, with the attempt.</summary>
    /// <param name="resource">The request to charge.</param>
    /// <param name="permitCount">The cost of the request.</param>
    /// <param name="logger">Creates the logger of the emergency transitions; called only when one is logged.</param>
    /// <param name="cancellationToken">Cancels the charge.</param>
    internal static async Task<(bool Acquired, ScimSearchRateAttempt Attempt)> AcquireAsync(
        ScimSearchRateRequest resource,
        int permitCount,
        Func<ILogger> logger,
        CancellationToken cancellationToken
    )
    {
        var options = resource.Options;
        var services = resource.Context.Services;
        var clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        var store = services.GetService<IScimSearchRateStorage>()
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The search rate coordinator is unavailable.");

        var normal = new ScimSearchRateAttempt(options, store, resource.Scope, permitCount, clock, resource.Candidates);
        var fallback = Fallback(options, services, store);
        var mark = EmergencyMark(options);

        var observed = fallback is { } shared
            ? await shared
                .Storage
                .ExchangeAsync([mark], values => values[mark], cancellationToken)
                .ConfigureAwait(false)
            : null;

        if (observed is null
            || (fallback is { } returning
                && await returning
                    .Options
                    .MayReturnToShared(resource.Context, cancellationToken)
                    .ConfigureAwait(false)))
        {
            bool? acquired;
            try
            {
                acquired = await normal
                    .AcquireAsync(resource.Reauthorize, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (ScimSearchRateUnavailableException error) when (resource.Candidates == 0
                && !error.OutcomeUnknown
                && fallback is { } entering
                && !normal.EnteredQueueOrCharged)
            {
                acquired = null;
                if (observed is null
                    && await entering
                        .Storage
                        .ExchangeAsync([mark], values => EnterEmergency(values, mark), cancellationToken)
                        .ConfigureAwait(false))
                {
                    ScimSearchRateLog.Emergency(logger());
                }
            }

            if (acquired.HasValue)
            {
                if (observed is not null
                    && fallback is { } recovered
                    && await recovered
                        .Storage
                        .ExchangeAsync([mark], values => LeaveEmergency(values, mark, observed), cancellationToken)
                        .ConfigureAwait(false))
                {
                    ScimSearchRateLog.Recovered(logger());
                }

                return (acquired.Value, normal);
            }
        }

        if (resource.Candidates > 0
            || fallback is not { } offline
            || clock.GetUtcNow() >= offline.Options.ExpiresAt)
        {
            throw new ScimSearchRateUnavailableException(false);
        }

        return await AcquireOfflineAsync(
                resource,
                permitCount,
                offline.Options,
                offline.Storage,
                clock,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Charges the bounded instance budget of the qualified emergency while the shared budget is unavailable, and
    ///     refuses a charge that completes after the emergency expired.
    /// </summary>
    private static async Task<(bool Acquired, ScimSearchRateAttempt Attempt)> AcquireOfflineAsync(
        ScimSearchRateRequest resource,
        int permitCount,
        ScimSearchRateEmergency emergency,
        IScimSearchRateStorage backup,
        TimeProvider clock,
        CancellationToken cancellationToken
    )
    {
        var local = new ScimSearchRateAttempt(
            Offline(resource.Options, emergency),
            backup,
            resource.Scope,
            permitCount,
            clock,
            resource.Candidates);

        var granted = await local
            .AcquireAsync(resource.Reauthorize, cancellationToken)
            .ConfigureAwait(false);

        if (clock.GetUtcNow() >= emergency.ExpiresAt)
        {
            throw new ScimSearchRateUnavailableException(false);
        }

        return (granted, local);
    }

    /// <summary>Pairs the emergency options with their own storage, which must differ from the shared one.</summary>
    private static (ScimSearchRateEmergency Options, IScimSearchRateStorage Storage)? Fallback(
        ScimSearchRateOptions options,
        IServiceProvider services,
        IScimSearchRateStorage store
    )
    {
        if (options.Emergency is not { } emergency)
        {
            return null;
        }

        var backup = emergency.Storage(services);
        if (backup is null
            || ReferenceEquals(backup, store))
        {
            throw new ScimSearchRateUnavailableException(false);
        }

        return (emergency, backup);
    }

    private static string EmergencyMark(
        ScimSearchRateOptions options
    ) => Convert.ToHexString(
        SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(new[] { "emergency-state", options.Installation, options.Instance })));

    /// <summary>Marks the shared budget as unavailable, unless another attempt marked it already.</summary>
    private static bool EnterEmergency(
        IDictionary<string, string?> values,
        string mark
    )
    {
        if (values[mark] is not null)
        {
            return false;
        }

        values[mark] = Guid
            .NewGuid()
            .ToString("N");

        return true;
    }

    /// <summary>Clears the mark this attempt observed, unless another attempt replaced it meanwhile.</summary>
    private static bool LeaveEmergency(
        IDictionary<string, string?> values,
        string mark,
        string? observed
    )
    {
        if (values[mark] != observed)
        {
            return false;
        }

        values[mark] = null;

        return true;
    }

    /// <summary>The options of the local emergency budget that stands in for the shared one.</summary>
    private static ScimSearchRateOptions Offline(
        ScimSearchRateOptions options,
        ScimSearchRateEmergency emergency
    ) => options with
    {
        Installation = "emergency/" + options.Installation,
        InstanceBudgets = true,
        Emergency = null,
        AllowWaiting = false,
        Client = emergency.Client,
        Aggregate = emergency.Aggregate,
    };

    /// <summary>Charges the budgets without a host limiter.</summary>
    private sealed class DirectLimiter : IScimSearchRateLimiter
    {
        public async ValueTask<IScimSearchRateLease> AcquireAsync(
            ScimSearchRateRequest request,
            int cost,
            CancellationToken cancellationToken
        )
        {
            var (acquired, attempt) = await ScimSearchRateCoordination
                .AcquireAsync(
                    request,
                    cost,
                    () => request
                        .Context
                        .Services
                        .GetRequiredService<ILoggerFactory>()
                        .CreateLogger(typeof(ScimSearchRateCoordination)),
                    cancellationToken)
                .ConfigureAwait(false);

            return new Lease(acquired, attempt);
        }
    }

    private sealed class Lease : IScimSearchRateLease
    {
        internal Lease(
            bool acquired,
            ScimSearchRateAttempt attempt
        )
        {
            IsAcquired = acquired;
            Attempt = attempt;
        }

        public bool IsAcquired { get; }

        public ScimSearchRateAttempt? Attempt { get; }

        // WHY: A direct charge holds nothing beyond the debit, which stays charged when the lease ends.
        public void Dispose() { }
    }
}
