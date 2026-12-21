namespace Doka.Scim.Protocol.Search;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class ScimPasswordCandidateAdmission : IScimPasswordCandidateAdmission
{
    private readonly ILogger _logger;
    private readonly IServiceProvider _services;

    /// <summary>Creates the admission of one service scope.</summary>
    /// <param name="services">The services of the scope.</param>
    /// <param name="logger">The logger of the admission events; null uses the category of this type.</param>
    public ScimPasswordCandidateAdmission(
        IServiceProvider services,
        ILogger? logger = null
    )
    {
        _services = services;
        _logger = logger ?? services.GetRequiredService<ILogger<ScimPasswordCandidateAdmission>>();
    }

    public Task AdmitLocalAsync(
        ScimProvisioningScope scope,
        int occurrences,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        return AdmitLocalSearchAsync([scope], occurrences, cancellationToken);
    }

    public async Task AdmitLocalSearchAsync(
        ImmutableArray<ScimProvisioningScope> scopes,
        int occurrences,
        CancellationToken cancellationToken
    )
    {
        if (scopes.IsDefaultOrEmpty)
        {
            throw new ArgumentException("At least one comparison scope is required.", nameof(scopes));
        }

        var scope = scopes[0];
        if (scopes.Any(item => item.TenantId != scope.TenantId
            || item.SourceId != scope.SourceId
            || item.ActorId != scope.ActorId
            || item.EntraConnectionId != scope.EntraConnectionId))
        {
            throw new ArgumentException("A candidate budget requires one authenticated inventory.", nameof(scopes));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(occurrences);
        var status = ScimHttpStatusCodes.ServiceUnavailable;
        try
        {
            // WHY: The indexable collection is walked by index; the body leaves it unchanged.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var i = 0; i < scopes.Length; i++)
            {
                var item = scopes[i];
                DemandGrant(_services, item);
            }

            await ChargeOnlyAsync(
                    _services,
                    scope,
                    occurrences,
                    _ => Task.FromResult(scopes.All(item => IsAuthorized(_services, item))),
                    cancellationToken)
                .ConfigureAwait(false);

            // WHY: The indexable collection is walked by index; the body leaves it unchanged.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var i = 0; i < scopes.Length; i++)
            {
                var item = scopes[i];
                DemandGrant(_services, item);
            }

            status = ScimHttpStatusCodes.Ok;
        }
        catch (ScimProtocolException error)
        {
            status = error.Status;
            throw;
        }
        finally
        {
            Admitted(_logger, scope.TenantId, scope.SourceId, scope.ActorId, occurrences, status);
        }
    }

    internal static bool IsAuthorized(
        IServiceProvider services,
        ScimProvisioningScope scope
    ) => services
            .GetService<ScimSearchRateOptions>()
            ?.CanComparePassword
            ?.Invoke(scope)
        == true;

    /// <summary>
    ///     Demands the comparison grant of every scope and charges the candidates of one search with its rate, then
    ///     confirms the search authorization. Records the outcome in every case.
    /// </summary>
    /// <param name="context">The operation context of the search.</param>
    /// <param name="limiter">Gets the host limiter of the search rate, or null to charge directly.</param>
    /// <param name="logger">Creates the logger of the admission event; called once, when the outcome is known.</param>
    /// <param name="scope">The provisioning scope of the search.</param>
    /// <param name="comparisonScopes">The scopes whose User password the filter compares.</param>
    /// <param name="occurrences">The number of candidates to charge.</param>
    /// <param name="sensitiveUri">Whether the request target carries a sensitive filter value.</param>
    /// <param name="reauthorize">Confirms the search authorization.</param>
    /// <param name="cancellationToken">Cancels the admission.</param>
    internal static async Task CheckAsync(
        ScimOperationContext context,
        Func<IScimSearchRateLimiter>? limiter,
        Func<ILogger> logger,
        ScimProvisioningScope scope,
        IEnumerable<ScimProvisioningScope> comparisonScopes,
        int occurrences,
        bool sensitiveUri,
        Func<CancellationToken, Task<bool>> reauthorize,
        CancellationToken cancellationToken
    )
    {
        var status = ScimHttpStatusCodes.ServiceUnavailable;
        try
        {
            if (sensitiveUri)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.Forbidden,
                    ScimErrorKeywords.Sensitive,
                    "Submit this filter in the body of a POST search.");
            }

            foreach (var comparisonScope in comparisonScopes)
            {
                DemandGrant(context.Services, comparisonScope);
            }

            using var charged = await ScimSearchRateAdmission
                .AcquireAsync(context, limiter, scope, reauthorize, occurrences, cancellationToken)
                .ConfigureAwait(false);

            if (!await reauthorize(cancellationToken)
                .ConfigureAwait(false))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.Forbidden,
                    null,
                    "The search authorization changed during admission.");
            }

            status = ScimHttpStatusCodes.Ok;
        }
        catch (ScimProtocolException error)
        {
            status = error.Status;
            throw;
        }
        finally
        {
            var admissionLogger = logger();
            Admitted(admissionLogger, scope.TenantId, scope.SourceId, scope.ActorId, occurrences, status);
        }
    }

    private static void DemandGrant(
        IServiceProvider services,
        ScimProvisioningScope scope
    )
    {
        if (!IsAuthorized(services, scope))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "Credential comparison requires a separate authorization.");
        }
    }

    internal static async Task ChargeOnlyAsync(
        IServiceProvider services,
        ScimProvisioningScope scope,
        int occurrences,
        Func<CancellationToken, Task<bool>> reauthorize,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var options = services.GetRequiredService<ScimSearchRateOptions>();
            var storage = services.GetService<IScimSearchRateStorage>()
                ?? throw new ScimProtocolException(
                    ScimHttpStatusCodes.ServiceUnavailable,
                    null,
                    "The candidate quota coordinator is unavailable.");

            var attempt = new ScimSearchRateAttempt(
                options,
                storage,
                scope,
                0,
                services.GetService<TimeProvider>() ?? TimeProvider.System,
                occurrences);

            if (!await attempt
                .AcquireAsync(reauthorize, cancellationToken)
                .ConfigureAwait(false))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.TooManyRequests,
                    null,
                    "The candidate quota is exhausted.");
            }
        }
        catch (Exception error) when (error is JsonException or ScimSearchRateUnavailableException)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The candidate quota coordinator is unavailable.");
        }
    }

    [LoggerMessage(
        EventId = 1645,
        EventName = "PasswordFilterAdmission",
        Level = LogLevel.Information,
        Message = "Password filter tenant {Tenant} source {Source} actor {Actor} occurrences {Occurrences} "
            + "status {Status}.")]
    private static partial void Admitted(
        ILogger logger,
        string tenant,
        string source,
        string actor,
        int occurrences,
        int status
    );
}
