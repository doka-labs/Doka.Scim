namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Compares the connected server with the configuration of the context. Returns the reason why the store cannot use
///     the server, or null.
/// </summary>
/// <param name="options">The EF options of the context.</param>
/// <param name="connection">The open connection.</param>
internal delegate string? ScimServerCheck(
    IDbContextOptions options,
    DbConnection connection
);
