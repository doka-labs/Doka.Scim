namespace Doka.Scim.ReferenceHost;

/// <summary>The temporal search budgets of the reference host, read from <c>Scim:SearchRate</c>.</summary>
internal static class ReferenceSearchRate
{
    /// <summary>
    ///     Builds the search rate policy when <c>Scim:SearchRate</c> is set, or returns null for a host that keeps the
    ///     provider's default budgets. <c>Client</c> and <c>Aggregate</c> each take <c>Capacity</c>,
    /// <c>Replenishment</c> and <c>Period</c>; an omitted budget keeps its default.
    /// </summary>
    internal static ScimSearchRateOptions? Options(
        IConfiguration configuration
    )
    {
        var section = configuration.GetSection("Scim:SearchRate");
        if (!section.Exists())
        {
            return null;
        }

        var defaults = new ScimSearchRateOptions();

        return defaults with
        {
            Client = section
                .GetSection("Client")
                .Get<ScimSearchRateBudget>()
            ?? defaults.Client,
            Aggregate = section
                .GetSection("Aggregate")
                .Get<ScimSearchRateBudget>()
            ?? defaults.Aggregate,
        };
    }
}
