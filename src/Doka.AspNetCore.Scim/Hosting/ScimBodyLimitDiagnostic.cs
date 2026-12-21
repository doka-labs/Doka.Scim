namespace Doka.AspNetCore.Scim.Hosting;

// WHY: A server limit below a SCIM limit rejects larger bodies before the provider can answer with a SCIM error.
// The provider must not raise host limits, so it reports each affected route once the endpoints are complete.
internal sealed partial class ScimBodyLimitDiagnostic : IHostedLifecycleService
{
    private readonly EndpointDataSource _endpoints;
    private readonly IOptions<KestrelServerOptions> _kestrel;
    private readonly ILogger<ScimBodyLimitDiagnostic> _logger;
    private readonly IServiceProvider _services;

    public ScimBodyLimitDiagnostic(
        EndpointDataSource endpoints,
        IOptions<KestrelServerOptions> kestrel,
        ILogger<ScimBodyLimitDiagnostic> logger,
        IServiceProvider services
    )
    {
        _services = services;
        _endpoints = endpoints;
        _kestrel = kestrel;
        _logger = logger;
    }

    public Task StartingAsync(
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    public Task StartAsync(
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    public Task StartedAsync(
        CancellationToken cancellationToken
    )
    {
        var serverWide = _kestrel.Value.Limits.MaxRequestBodySize;
        var findings = _endpoints
            .Endpoints
            .OfType<RouteEndpoint>()
            .Select(endpoint => endpoint
                    .Metadata
                    .GetMetadata<ScimBodyLimit>()
                    ?.Bytes(_services) is { } scim
                && ScimBodyLimit.ServerLimit(endpoint, serverWide) is { } server
                && server < scim
                    ? (Route: endpoint.RoutePattern.RawText ?? endpoint.DisplayName ?? string.Empty, server, scim)
                    : ((string Route, long Server, int Scim)?)null)
            .OfType<(string Route, long Server, int Scim)>()
            .Distinct();

        foreach (var (route, server, scim) in findings)
        {
            ServerLimitBelowScimLimit(_logger, server, route, scim);
        }

        return Task.CompletedTask;
    }

    public Task StoppingAsync(
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    public Task StopAsync(
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    public Task StoppedAsync(
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    [LoggerMessage(
        4016,
        LogLevel.Warning,
        "The server accepts at most {ServerBytes} request body bytes on {Route}, fewer than the {ScimBytes} bytes the "
        + "SCIM provider allows. The server rejects larger requests without a SCIM error.")]
    private static partial void ServerLimitBelowScimLimit(
        ILogger logger,
        long serverBytes,
        string route,
        int scimBytes
    );
}
