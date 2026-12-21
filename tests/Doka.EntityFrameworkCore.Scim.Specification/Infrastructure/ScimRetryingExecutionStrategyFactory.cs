namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Creates the retrying execution strategy of a host that opted into retries on failure.</summary>
internal sealed class ScimRetryingExecutionStrategyFactory : IExecutionStrategyFactory
{
    private readonly ExecutionStrategyDependencies _dependencies;

    public ScimRetryingExecutionStrategyFactory(
        ExecutionStrategyDependencies dependencies
    )
    {
        _dependencies = dependencies;
    }

    public IExecutionStrategy Create() => new ScimRetryingExecutionStrategy(_dependencies);
}
