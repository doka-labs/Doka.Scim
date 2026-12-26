namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Keeps the speed of the machine out of the results of the hosts the tests start.</summary>
internal static class ScimTestBudget
{
    // WHY: The default budget ends an operation after 30 seconds of real time, so a busy machine could turn a correct
    // case red. This budget outlasts any test run; a case about the budget itself registers its own afterwards.
    private static readonly TimeSpan s_beyondAnyRun = TimeSpan.FromDays(1);

    /// <summary>A time that exhausts the budget on a clock a test moves.</summary>
    internal static TimeSpan Exceeded => 2 * s_beyondAnyRun;

    /// <summary>Extends the services of a host with a budget that no test run exhausts.</summary>
    /// <param name="services">The services of the host.</param>
    extension(
        IServiceCollection services
    )
    {
        /// <summary>Registers the budget; a budget registered later takes precedence.</summary>
        internal IServiceCollection AddScimTestBudget() => services.AddSingleton(
            new ScimOperationBudgetOptions
            {
                Read = s_beyondAnyRun,
                Write = s_beyondAnyRun,
            });
    }
}
