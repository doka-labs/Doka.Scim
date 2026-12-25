namespace Doka.AspNetCore.Scim.Search;

public static partial class ScimSearchHosting
{
    private const string RateFeature = "search.rate";

    /// <summary>Describes the effective rate policy: its budgets, their algorithms and scope, and the queue.</summary>
    private static ScimFeatureDiagnostic Rate(
        IServiceProvider services
    )
    {
        var options = services.GetService<ScimSearchRateOptions>() ?? new ScimSearchRateOptions();
        if (options.GatewayAdmission is not null)
        {
            return new ScimFeatureDiagnostic(
                RateFeature,
                ScimFeatureState.Active,
                "The host's gateway policy admits every search; the provider charges no search budget of its own.",
                null);
        }

        if (services.GetService<IScimSearchRateStorage>() is null)
        {
            return Missing(
                RateFeature,
                nameof(IScimSearchRateStorage),
                "Register the resource store with AddScimResourceStore, or a trusted gateway quota policy.");
        }

        List<string> parts =
        [
            string.Create(
                CultureInfo.InvariantCulture,
                $"Installation \"{options.Installation}\", policy revision {options.PolicyRevision}, "
                + $"acquisition {options.Acquisition}, budgets {RateScope(options.InstanceBudgets, options)}."),
        ];

        if (options.Acquisition != ScimSearchRateAcquisition.InstallationOnly)
        {
            parts.Add("Client budget: " + Describe(options.Client));
        }

        if (options.Acquisition != ScimSearchRateAcquisition.ClientOnly)
        {
            parts.Add("Installation budget: " + Describe(options.Aggregate));
        }

        parts.Add(
            options.AllowWaiting
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"Queue {RateScope(options.InstanceBudgets || options.InstanceQueue, options)}: "
                    + $"{options.QueueCapacity} positions, at most {options.MaximumWait:c}, "
                    + $"{(options.NewestFirst ? "newest" : "oldest")} first.")
                : "Waiting is off.");

        return new ScimFeatureDiagnostic(RateFeature, ScimFeatureState.Active, string.Join(' ', parts), null);
    }

    private static string RateScope(
        bool isPerInstance,
        ScimSearchRateOptions options
    ) => isPerInstance
        ? $"of instance \"{options.Instance}\""
        : "shared by all instances";

    private static string Describe(
        ScimSearchRateBudget budget
    ) => budget.Algorithm switch
    {
        ScimSearchRateAlgorithm.FixedWindow => string.Create(
            CultureInfo.InvariantCulture,
            $"{budget.Algorithm}, {budget.Capacity} units per {budget.Period:c}."),
        ScimSearchRateAlgorithm.SlidingWindow => string.Create(
            CultureInfo.InvariantCulture,
            $"{budget.Algorithm}, {budget.Capacity} units per {budget.Period:c} in {budget.Segments} segments."),
        _ => string.Create(
            CultureInfo.InvariantCulture,
            $"{budget.Algorithm}, capacity {budget.Capacity}, {budget.Replenishment} units per {budget.Period:c}."),
    };
}
