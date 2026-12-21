namespace Doka.Scim.Protocol.Search;

internal static class ScimSearchRateAdmission
{
    private static readonly ScimSearchRateOptions s_default = new();

    /// <summary>Charges the temporal search budgets, or verifies the trusted gateway admission instead.</summary>
    /// <param name="context">The operation context the host policies receive.</param>
    /// <param name="limiter">Gets the host limiter; called once, after the cost check; null charges directly.</param>
    /// <param name="scope">The provisioning scope of the search.</param>
    /// <param name="reauthorize">Confirms the search authorization while the request waits.</param>
    /// <param name="candidates">The password candidates charged together with the search.</param>
    /// <param name="cancellationToken">Cancels the charge.</param>
    internal static async Task<IScimSearchRateLease> AcquireAsync(
        ScimOperationContext context,
        Func<IScimSearchRateLimiter>? limiter,
        ScimProvisioningScope scope,
        Func<CancellationToken, Task<bool>> reauthorize,
        int candidates,
        CancellationToken cancellationToken
    )
    {
        // WHY: The search budgets protect the search endpoint from clients; a file run is admitted as a whole, so
        // the key searches of its records draw on no budget.
        if (context.RunAdmitted)
        {
            return new RunLease();
        }

        var services = context.Services;
        var options = services.GetService<ScimSearchRateOptions>() ?? s_default;
        options.Validate();
        if (options.GatewayAdmission is { } gateway)
        {
            async Task VerifyGatewayAsync(
                CancellationToken innerCancellationToken
            )
            {
                if (!await gateway(context, scope, innerCancellationToken)
                    .ConfigureAwait(false))
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.ServiceUnavailable,
                        null,
                        "The gateway search quota admission is unverified.");
                }
            }

            if (candidates == 0)
            {
                await VerifyGatewayAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                if (!options.SupportsGatewayCandidates)
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.ServiceUnavailable,
                        null,
                        "Combined gateway candidate admission is unverified.");
                }

                await VerifyGatewayAsync(cancellationToken)
                    .ConfigureAwait(false);

                await ScimPasswordCandidateAdmission
                    .ChargeOnlyAsync(services, scope, candidates, reauthorize, cancellationToken)
                    .ConfigureAwait(false);
            }

            return new GatewayLease();
        }

        var cost = options.Weight?.Invoke(context, scope) ?? 1;
        if (cost <= 0
            || cost > options.MaximumWeight)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.InternalServerError,
                null,
                "The configured search weight exceeds its validated range.");
        }

        var active = limiter?.Invoke() ?? ScimSearchRateCoordination.Direct;
        try
        {
            var lease = await active
                .AcquireAsync(
                    new ScimSearchRateRequest(context, scope, options, reauthorize, candidates),
                    cost,
                    cancellationToken)
                .ConfigureAwait(false);

            if (lease.IsAcquired)
            {
                return lease;
            }

            lease.Dispose();
            throw new ScimProtocolException(
                ScimHttpStatusCodes.TooManyRequests,
                null,
                "The search request rate limit is exhausted.");
        }
        catch (JsonException)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The persisted search rate state cannot be verified.");
        }
        catch (ScimSearchRateUnavailableException)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The search rate coordinator is unavailable.");
        }
    }

    // WHY: Measured with benchmarks/Doka.Scim.Benchmarks (AwaitAllocationBenchmarks): a result that completes
    // synchronously allocates 72 B as Task and none as ValueTask, while a suspended call allocates more as ValueTask.
    // The provider enters for every request, and the local coordinator completes synchronously whenever a permit is
    // free.
    internal static async ValueTask<IScimAdmissionLease> EnterWorkAsync(
        ScimOperationContext context,
        Func<IScimAdmissionCoordinator> admission,
        ScimProvisioningScope scope,
        IScimSearchRateLease rate,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await ScimAdmissionGuard
                .EnterAsync(context, admission(), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException
            && rate.Attempt is not null
            && context
                .Services
                .GetService<ScimSearchRateOptions>()
                ?.CorrectBeforeExecution
                ?.Invoke(scope, error)
            == true)
        {
            await rate
                .Attempt
                .CorrectAsync(CancellationToken.None)
                .ConfigureAwait(false);

            throw;
        }
    }

    /// <summary>The admission of a search that a run admitted as a whole; it holds no charge.</summary>
    private sealed class RunLease : IScimSearchRateLease
    {
        public bool IsAcquired => true;

        public ScimSearchRateAttempt? Attempt => null;

        // WHY: The run charged no budget, so nothing is held here to release.
        public void Dispose() { }
    }

    /// <summary>The admission a trusted gateway attested; it holds no charge of its own.</summary>
    private sealed class GatewayLease : IScimSearchRateLease
    {
        public bool IsAcquired => true;

        public ScimSearchRateAttempt? Attempt => null;

        // WHY: The gateway charged its own quota; nothing is held here to release.
        public void Dispose() { }
    }
}
