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

    protected override bool ShouldRetryOn(
        Exception exception
    ) => exception is ScimTransientFailure;
}
