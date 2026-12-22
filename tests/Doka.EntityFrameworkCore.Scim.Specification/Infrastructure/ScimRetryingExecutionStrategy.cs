namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// An execution strategy that retries on failure, like the strategies hosts enable with <c>EnableRetryOnFailure</c>,
/// and treats only <see cref="ScimTransientFailure" /> as transient, so a test decides which failure repeats a unit.
/// </summary>
internal sealed class ScimRetryingExecutionStrategy : ExecutionStrategy
{
    public ScimRetryingExecutionStrategy(
        ExecutionStrategyDependencies dependencies
    ) : base(dependencies, 3, TimeSpan.FromMilliseconds(10)) { }

    /// <summary>Makes the contexts of the options run their units through this strategy.</summary>
    /// <remarks>
    /// WHY: On SQL Server every EF compatibility level needs an internal service provider of its own, and EF Core
    /// throws once a process holds twenty of them. A replaced IExecutionStrategyFactory doubles those providers, so
    /// there the strategy is set on the provider extension, which EF Core does not compare when it looks for a cached
    /// provider. The MySQL provider's factory ignores that option, so the other engines keep the replaced factory.
    /// </remarks>
    internal static TBuilder Use<TBuilder>(
        TBuilder options
    )
        where TBuilder : DbContextOptionsBuilder
    {
        if (!SetsStrategyAsOption(options))
        {
            options.ReplaceService<IExecutionStrategyFactory, ScimRetryingExecutionStrategyFactory>();
            return options;
        }

        // WHY: EF Core keys an options extension by its runtime type, so the provider extension is replaced in place.
        ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(
            RelationalOptionsExtension
                .Extract(options.Options)
                .WithExecutionStrategyFactory(dependencies => new ScimRetryingExecutionStrategy(dependencies)));

        return options;
    }

    /// <summary>Reports whether the provider of the options takes an execution strategy as an option.</summary>
    internal static bool SetsStrategyAsOption(
        DbContextOptionsBuilder options
    ) => RelationalOptionsExtension
            .Extract(options.Options)
            .GetType()
            .Namespace
            ?.StartsWith("Microsoft.EntityFrameworkCore.SqlServer", StringComparison.Ordinal)
        == true;

    protected override bool ShouldRetryOn(
        Exception exception
    ) => exception is ScimTransientFailure;
}
