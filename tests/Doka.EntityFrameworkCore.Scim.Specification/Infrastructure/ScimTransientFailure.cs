namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A database failure that <see cref="ScimRetryingExecutionStrategy" /> treats as transient, like a dropped connection
/// under a strategy enabled with <c>EnableRetryOnFailure</c>.
/// </summary>
internal sealed class ScimTransientFailure : DbException
{
    public ScimTransientFailure() : base("The test connection dropped.") { }

    public override bool IsTransient => true;
}
