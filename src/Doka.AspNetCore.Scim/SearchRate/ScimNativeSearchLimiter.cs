namespace Doka.AspNetCore.Scim.Search;

/// <summary>The search rate limiter of one host lifetime, as a rate limiter of the ASP.NET Core host.</summary>
internal sealed class ScimNativeSearchLimiter : PartitionedRateLimiter<ScimSearchRateRequest>, IScimSearchRateLimiter
{
    private static readonly ConditionalWeakTable<IHostApplicationLifetime, ScimNativeSearchLimiter> s_limiters = new();

    async ValueTask<IScimSearchRateLease> IScimSearchRateLimiter.AcquireAsync(
        ScimSearchRateRequest request,
        int cost,
        CancellationToken cancellationToken
    ) => (ScimSearchAdmissionLease)await AcquireAsync(request, cost, cancellationToken)
        .ConfigureAwait(false);

    /// <summary>Gets the limiter of the host the services belong to.</summary>
    internal static ScimNativeSearchLimiter For(
        IServiceProvider services
    ) => s_limiters.GetValue(
        services.GetRequiredService<IHostApplicationLifetime>(),
        _ => new ScimNativeSearchLimiter());

    public override RateLimiterStatistics? GetStatistics(
        ScimSearchRateRequest resource
    ) => null;

    protected override RateLimitLease AttemptAcquireCore(
        ScimSearchRateRequest resource,
        int permitCount
    ) => throw new NotSupportedException("Shared temporal budgets require asynchronous acquisition.");

    protected override async ValueTask<RateLimitLease> AcquireAsyncCore(
        ScimSearchRateRequest resource,
        int permitCount,
        CancellationToken cancellationToken
    )
    {
        var (acquired, attempt) = await ScimSearchRateCoordination
            .AcquireAsync(
                resource,
                permitCount,
                () => resource.Context.Services.GetRequiredService<ILogger<ScimNativeSearchLimiter>>(),
                cancellationToken)
            .ConfigureAwait(false);

        return new ScimSearchAdmissionLease(acquired, attempt);
    }
}
