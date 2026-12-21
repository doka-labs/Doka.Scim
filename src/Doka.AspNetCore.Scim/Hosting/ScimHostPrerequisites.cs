namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>Checks the registrations the handlers of one entry point resolve, before its endpoints are added.</summary>
internal sealed class ScimHostPrerequisites
{
    private readonly string _entryPoint;
    private readonly IServiceProviderIsService _registrations;
    private readonly IServiceProvider _services;

    // WHY: The handlers resolve these services from the request scope. A missing one would answer every request
    // with an unhandled exception, so it is reported while the host maps the endpoints. The checks read the
    // registrations only; only the client agreement check constructs the agreements, and none opens a database.
    internal ScimHostPrerequisites(
        IEndpointRouteBuilder endpoints,
        string entryPoint
    )
    {
        _entryPoint = entryPoint;
        _services = endpoints.ServiceProvider;
        _registrations = endpoints.ServiceProvider.GetRequiredService<IServiceProviderIsService>();
    }

    internal ScimHostPrerequisites ResourceStore() => Require(
        "provider",
        typeof(IScimResourceService),
        "Register the application's SCIM store with AddScimResourceStore<TContext>().");

    // WHY: The configured channels authorize every operation and discovery; the host resolvers are optional and
    // only narrow them.
    internal ScimHostPrerequisites ProvisioningAccess() => Channels();

    // WHY: A REST POST keeps its answer for retries, protected because it carries the record.
    internal ScimHostPrerequisites IdempotencyStore() => Require(
            "restChannel",
            typeof(IScimIdempotencyStore),
            "Register the application's SCIM store with AddScimResourceStore<TContext>().")
        .Require("restChannel", typeof(IDataProtectionProvider), "Register data protection or call AddScimProvider().");

    internal ScimHostPrerequisites DiscoveryAccess() => Channels();

    private ScimHostPrerequisites Channels()
    {
        if (!_registrations.IsService(typeof(ScimChannelRegistry)))
        {
            throw new ScimFeatureDiagnostic(
                    "provider",
                    ScimFeatureState.MissingPrerequisite,
                    $"{_entryPoint} requires the configured SCIM channels.",
                    "Register the channels with AddScimChannels(catalog, channels => ...) before mapping SCIM.")
                .ConfigurationError();
        }

        return this;
    }

    // WHY: Two agreements for one client would answer every request they both match with status 503. Each
    // agreement is an immutable value that names its client, so the conflict is reported before the first request.
    // A scope resolves them whatever lifetime the host registered them with.
    internal ScimHostPrerequisites ClientAgreements()
    {
        using var scope = _services.CreateScope();
        var conflict = ScimMemberAgreement.Conflict(scope.ServiceProvider.GetServices<ScimMemberAgreement>())
            ?? ScimDuplicateAgreement.Conflict(scope.ServiceProvider.GetServices<ScimDuplicateAgreement>());

        if (conflict is not null)
        {
            throw new InvalidOperationException(
                $"{_entryPoint} found more than one {conflict}. Register at most one agreement for each of them.");
        }

        // WHY: Responses that mirror members need the carriers each write records; without a store that records
        // them every response would fall back, so the host learns it before the first request.
        if (scope
                .ServiceProvider
                .GetServices<ScimMemberAgreement>()
                .Any(agreement => agreement.MirrorInResponses)
            && !_registrations.IsService(typeof(IScimMemberCarrierStore)))
        {
            throw new ScimFeatureDiagnostic(
                    "memberAgreements",
                    ScimFeatureState.MissingPrerequisite,
                    $"{_entryPoint} requires {nameof(IScimMemberCarrierStore)} for a member agreement that mirrors "
                    + "responses.",
                    "Register the SCIM store with AddScimResourceStore<TContext>(), which records member carriers.")
                .ConfigurationError();
        }

        return this;
    }

    // WHY: Without AddScimProvider the complete provider would start and answer requests while stored
    // credentials cannot be sealed and no worker delivers, expires or cleans up anything. Nothing in a request
    // reveals the missing workers, so the host learns it here.
    internal void ProviderServices()
    {
        if (!_registrations.IsService(typeof(ScimProviderServices)))
        {
            throw new ScimFeatureDiagnostic(
                    "provider",
                    ScimFeatureState.MissingPrerequisite,
                    $"{_entryPoint} requires the services AddScimProvider registers.",
                    "Call AddScimProvider() on the host's service collection before building the host.")
                .ConfigurationError();
        }
    }

    /// <summary>
    ///     Checks asynchronous execution once the host registered its authority and reports whether it runs.
    /// </summary>
    internal bool AsyncResults()
    {
        if (!_registrations.IsService(typeof(IScimAsyncAuthority)))
        {
            return false;
        }

        Require(
            "asyncResults",
            typeof(ScimAsyncOptions),
            "Call AddScimProvider() on the host's service collection; it registers asynchronous execution.");

        Require(
            "asyncResults",
            typeof(IScimAsyncStore),
            "Register the durable SCIM store with AddScimResourceStore<TContext>().");

        Require("asyncResults", typeof(TimeProvider), "Register a time provider or call AddScimProvider().");
        Require("asyncResults", typeof(IDataProtectionProvider), "Register data protection or call AddScimProvider().");

        return true;
    }

    private ScimHostPrerequisites Require(
        string feature,
        Type service,
        string remedy
    )
    {
        if (!_registrations.IsService(service))
        {
            throw new ScimFeatureDiagnostic(
                feature,
                ScimFeatureState.MissingPrerequisite,
                $"{_entryPoint} requires {service.Name}.",
                remedy).ConfigurationError();
        }

        return this;
    }
}
