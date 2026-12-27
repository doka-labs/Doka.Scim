namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Names the services of a database adapter in an internal EF service provider, so that a context can tell whether
///     a provider the host built contains them.
/// </summary>
/// <param name="RowLocks">The locking read implementation, or nothing when the isolation suffices.</param>
/// <param name="Interceptor">The interceptor that prepares the connections of the engine, or nothing.</param>
internal sealed record ScimEngineServices(
    Type? RowLocks,
    Type? Interceptor
)
{
    /// <summary>Gets whether the store depends on a service of the adapter.</summary>
    internal bool AreRequired => RowLocks is not null || Interceptor is not null;
}
