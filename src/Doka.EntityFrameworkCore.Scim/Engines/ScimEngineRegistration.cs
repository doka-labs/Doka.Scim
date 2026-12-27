namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Records the SCIM rules of a database engine on the EF options of a context.</summary>
internal static class ScimEngineRegistration
{
    /// <summary>
    /// Adds or replaces the SCIM engine rules; a database adapter calls this from its <c>UseScim()</c> inside the
    /// native provider callback.
    /// </summary>
    /// <param name="options">The EF options builder behind the native provider builder.</param>
    /// <param name="engine">The rules and services the engine needs.</param>
    internal static void Register(
        DbContextOptionsBuilder options,
        ScimEngineOptions engine
    ) => ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(engine);
}
