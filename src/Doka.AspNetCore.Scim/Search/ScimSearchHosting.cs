namespace Doka.AspNetCore.Scim.Search;

/// <summary>
///     Checks configured search bindings through the same trusted grants and capabilities used by search requests.
/// </summary>
[PublicAPI]
public static partial class ScimSearchHosting
{
    /// <summary>
    ///     Inspects a mounted catalog for one authenticated host binding, without issuing searches or changing state.
    /// </summary>
    public static Task<IReadOnlyList<ScimFeatureDiagnostic>> InspectAsync(
        IServiceProvider services,
        ClaimsPrincipal principal,
        ScimResourceCatalog catalog,
        CancellationToken cancellationToken
    ) => InspectAsync(services, principal, catalog, true, cancellationToken);

    private static async Task<IReadOnlyList<ScimFeatureDiagnostic>> InspectAsync(
        IServiceProvider services,
        ClaimsPrincipal principal,
        ScimResourceCatalog catalog,
        bool inspectRuntimeState,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(catalog);
        if (principal.Identities.All(identity => !identity.IsAuthenticated))
        {
            throw new ArgumentException("Supply an authenticated host binding.", nameof(principal));
        }

        await using var lifetime = services.CreateAsyncScope();
        var scoped = lifetime.ServiceProvider;
        if (ScimChannelAccessResolver.Find(scoped, null, ScimChannelKind.Scim, true) is not { } resolver)
        {
            return
            [
                Missing(
                    "search.authorization",
                    nameof(ScimChannelExtensions.AddScimChannels),
                    "Register the channels with AddScimChannels before mounting search."),
            ];
        }

        List<ScimFeatureDiagnostic> rows = [];
        List<(ScimProvisioningAccess Access, ScimSearchGrant Grant, bool Device)> grants = [];
        ScimFeatureDiagnostic? unavailableBinding = null;
        List<(ScimSearchGrant Grant, ScimSearchOptions Options)> rootBindings = [];
        var resourceTypes = catalog.ResourceTypes;

        // WHY: The indexable collection is walked by index; the body leaves it unchanged.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < resourceTypes.Length; i++)
        {
            var type = resourceTypes[i];
            var access = await resolver
                .ResolveAsync(principal, type, ScimProvisioningOperation.Search, null, cancellationToken)
                .ConfigureAwait(false);

            if (!ScimSearchPrerequisites.CanSearch(access, type))
            {
                continue;
            }

            var grant = access.EffectiveSearchGrant;
            var feature = "search.collection." + type.Name;
            var device = ScimSearchPrerequisites.IsDevice(type);
            grants.Add((access, grant, device));
            if (await InspectGrantAsync(scoped, access, grant, feature, inspectRuntimeState, cancellationToken)
                    .ConfigureAwait(false) is { } unavailable)
            {
                unavailableBinding = unavailable;
                rows.Add(unavailableBinding);
                continue;
            }

            var service = await ScimOperationCapabilities
                .ResolveAsync(scoped, principal, null, ScimChannelKind.Scim, access, cancellationToken)
                .ConfigureAwait(false);

            InspectBinding(
                scoped,
                catalog,
                type,
                (access, grant, service),
                inspectRuntimeState,
                rows,
                rootBindings,
                ref unavailableBinding);
        }

        if (grants.Count > 0)
        {
            rows.Add(RootDiagnostic(scoped, grants, rootBindings, unavailableBinding));
            if (inspectRuntimeState)
            {
                rows.Add(Rate(scoped));
            }
        }

        return rows.AsReadOnly();
    }

    /// <summary>
    ///     Checks the Entra profile prerequisites and the options of a search grant. Returns the diagnostic of the
    ///     first missing prerequisite, or null when the grant can serve searches.
    /// </summary>
    private static async Task<ScimFeatureDiagnostic?> InspectGrantAsync(
        IServiceProvider scoped,
        ScimProvisioningAccess access,
        ScimSearchGrant grant,
        string feature,
        bool inspectRuntimeState,
        CancellationToken cancellationToken
    )
    {
        if (access.Scope.EntraConnectionId is not null
            && scoped.GetService<IScimEntraProfileVerifier>() is null)
        {
            return Missing(
                feature,
                nameof(IScimEntraProfileVerifier),
                "Register the Entra profile verifier for this connection.");
        }

        if (inspectRuntimeState)
        {
            try
            {
                await access
                    .EnsureProfileAsync(scoped, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (ScimProtocolException error) when (error.Status == ScimHttpStatusCodes.ServiceUnavailable)
            {
                return new ScimFeatureDiagnostic(
                    feature,
                    ScimFeatureState.ApprovalRequired,
                    "The Entra connection of this binding is not active in its source.",
                    "Activate the connection with EfScimEntraProfiles after its inventory scan.");
            }
        }

        try
        {
            ScimSearchRequest.ValidateOptions(grant.Options);
        }
        catch (ArgumentException)
        {
            return Missing(
                feature,
                "valid search grant options",
                "Review the configured pagination limits, sort path and enabled methods.");
        }

        return null;
    }

    /// <summary>
    ///     Adds the diagnostics of one granted resource type under its effective pagination, and records the
    ///     binding that leaves the root search unavailable.
    /// </summary>
    private static void InspectBinding(
        IServiceProvider scoped,
        ScimResourceCatalog catalog,
        ScimResourceTypeDefinition type,
        (ScimProvisioningAccess Access, ScimSearchGrant Grant, ScimServiceCapabilities? Service) binding,
        bool inspectRuntimeState,
        List<ScimFeatureDiagnostic> rows,
        List<(ScimSearchGrant Grant, ScimSearchOptions Options)> rootBindings,
        ref ScimFeatureDiagnostic? unavailableBinding
    )
    {
        var (access, grant, service) = binding;
        var feature = "search.collection." + type.Name;
        var device = ScimSearchPrerequisites.IsDevice(type);
        if (ScimSearchCapabilities.DefaultIsDisabled(grant.Options, service))
        {
            unavailableBinding = Missing(
                feature,
                "an available default pagination method",
                "Leave the default method of the resource search grant unset or choose a method the "
                + "service configuration enables.");

            rows.Add(unavailableBinding);
            rows.Add(unavailableBinding with { Feature = feature + ".pagination" });

            return;
        }

        var options = ScimSearchCapabilities.Effective(grant.Options, service);
        if (options is null)
        {
            unavailableBinding = Missing(
                feature,
                "a common pagination method",
                "Align cursor or index support in the service configuration and the resource search grant.");

            rows.Add(unavailableBinding);
            rows.Add(unavailableBinding with { Feature = feature + ".pagination" });

            return;
        }

        var cursor = options.AllowCursor
            ? Cursor(scoped, feature + ".cursor")
            : Disabled(feature + ".cursor");

        rootBindings.Add((grant, options));
        if ((!options.AllowOffset || grant.Options.DefaultMethod == ScimPaginationMethod.Cursor)
            && cursor.State == ScimFeatureState.MissingPrerequisite)
        {
            unavailableBinding = cursor with { Feature = feature };
            rows.Add(unavailableBinding);
        }
        else
        {
            var execution = Execution(scoped, feature, grant, root: false, device);
            rows.Add(execution);
            if (execution.State == ScimFeatureState.MissingPrerequisite)
            {
                return;
            }
        }

        if (inspectRuntimeState
            && options.AllowFilter
            && type.BaseSchema.Id == ScimIdentitySchemas.User.Id
            && type.BaseSchema.TryGetAttribute(ScimAttributeNames.Password, out _)
            && ScimPasswordCandidateAdmission.IsAuthorized(scoped, access.Scope.WithReferenceCatalog(catalog)))
        {
            var missing = InspectPasswordEquality(scoped);
            rows.Add(
                missing.Count == 0
                    ? Active(feature + ".password.eq")
                    : new ScimFeatureDiagnostic(
                        feature + ".password.eq",
                        ScimFeatureState.MissingPrerequisite,
                        string.Join(" ", missing.Select(item => item.Reason)),
                        string.Join(" ", missing.Select(item => item.Remedy))));
        }

        rows.Add(cursor);
        rows.Add(
            options.AllowOffset
                ? Active(feature + ".index")
                : Disabled(feature + ".index"));
    }

    private static ScimFeatureDiagnostic RootDiagnostic(
        IServiceProvider scoped,
        List<(ScimProvisioningAccess Access, ScimSearchGrant Grant, bool Device)> grants,
        List<(ScimSearchGrant Grant, ScimSearchOptions Options)> rootBindings,
        ScimFeatureDiagnostic? unavailableBinding
    )
    {
        var first = grants[0];
        var root = unavailableBinding is null
            ? Execution(scoped, "search.root", first.Grant, root: true, grants.Any(binding => binding.Device))
            : unavailableBinding with { Feature = "search.root" };

        if (root.State == ScimFeatureState.Active
            && (grants.Any(item => !item.Access.HasSameReadContext(first.Access)
                    || !ScimSearchPrerequisites.ValidConsistency(item.Grant))
                || ScimSearchOperation.CommonRootOptions(rootBindings) is null))
        {
            root = Missing(
                "search.root",
                "a consistent root search binding",
                "Align the granted read contexts, pagination policies and consistency contracts "
                + "for the mounted resource types.");
        }

        return root;
    }

    /// <summary>
    ///     Rejects missing prerequisites for this configured binding before the host accepts its requests.
    /// </summary>
    public static async Task ValidateAsync(
        IServiceProvider services,
        ClaimsPrincipal principal,
        ScimResourceCatalog catalog,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(catalog);

        var result = await InspectAsync(services, principal, catalog, false, cancellationToken)
            .ConfigureAwait(false);

        var missing = result.FirstOrDefault(row => row.State == ScimFeatureState.MissingPrerequisite);
        if (missing is not null)
        {
            throw missing.ConfigurationError();
        }
    }

    /// <summary>
    ///     Lists missing implementation prerequisites for password equality without resolving an executor or inspecting
    ///     caller grants.
    /// </summary>
    public static IReadOnlyList<ScimFeatureDiagnostic> InspectPasswordEquality(
        IServiceProvider services
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        var registrations = services.GetRequiredService<IServiceProviderIsService>();
        var missing =
            ScimPasswordComparisonReadiness.Missing(registrations.IsService(typeof(IScimPasswordCandidateAdmission)));

        var diagnostics = missing
            .Select(item => item switch
            {
                ScimPasswordComparisonRequirement.CandidateAdmission => new ScimFeatureDiagnostic(
                    nameof(ScimPasswordComparisonRequirement.CandidateAdmission),
                    ScimFeatureState.MissingPrerequisite,
                    "The host has no coordinator for password comparison authorization and rate limits.",
                    "Configure the authorized comparison policy and its budgets with AddScimSearchRate."),
                ScimPasswordComparisonRequirement.ConfidentialComparisonIndex => new ScimFeatureDiagnostic(
                    nameof(ScimPasswordComparisonRequirement.ConfidentialComparisonIndex),
                    ScimFeatureState.MissingPrerequisite,
                    "The current search implementation has no qualified confidential comparison index.",
                    "Use a provider implementation with a qualified comparison index "
                    + "before enabling password equality."),
                _ => throw new InvalidOperationException("Unknown password search prerequisite."),
            })
            .ToList();

        if (!registrations.IsService(typeof(IScimSearchRateStorage)))
        {
            diagnostics.Add(
                Missing(
                    "CandidateQuotaStorage",
                    nameof(IScimSearchRateStorage),
                    "Register candidate quota storage for password comparisons, including gateway-admitted searches."));
        }

        var options = services.GetService<ScimSearchRateOptions>();
        if (options?.CanComparePassword is null)
        {
            diagnostics.Add(
                Missing(
                    "ComparisonAuthorization",
                    "a configured password comparison authorization policy",
                    "Set ScimSearchRateOptions.CanComparePassword to the host's dedicated comparison grant check."));
        }

        if (options is { GatewayAdmission: not null, SupportsGatewayCandidates: false })
        {
            diagnostics.Add(
                Missing(
                    "GatewayCandidateOrder",
                    "SearchFirst ordering for gateway candidate admission",
                    "Use SearchFirst for gateway admission or use native admission for the configured budget order."));
        }

        return diagnostics.AsReadOnly();
    }
}
