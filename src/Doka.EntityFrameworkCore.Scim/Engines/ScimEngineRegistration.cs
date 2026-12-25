namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Records the SCIM rules of a database engine on the EF options of a context.</summary>
internal static class ScimEngineRegistration
{
    /// <summary>
    /// Adds or replaces the SCIM engine rules; a database adapter calls this from its <c>UseScim()</c> inside the
    /// native provider callback.
    /// </summary>
    /// <param name="options">The EF options builder behind the native provider builder.</param>
    /// <param name="rowLocks">The locking read implementation the engine needs, or nothing.</param>
    /// <param name="serverCheck">The comparison of the connected server with the configuration, or nothing.</param>
    internal static void Register(
        DbContextOptionsBuilder options,
        Type? rowLocks,
        ScimServerCheck? serverCheck
    ) => ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(
        new ScimEngineOptions(rowLocks, serverCheck));
}
