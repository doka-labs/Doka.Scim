namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>The outcome of a host creation: the created id and whether the command denied the creator.</summary>
internal sealed record ScimCreationAttempt(
    string? Id,
    bool Denied
);

/// <summary>The user count of a source and its journal entries.</summary>
internal sealed record ScimCreationSource(
    int Users,
    (string ResourceId, string Tenant, string Source, string Actor, long Revision)[] Journal
);

/// <summary>The host admin command that creates an account after it authenticated a token.</summary>
internal static class ScimHostAdminCreation
{
    private const string ExclusiveLogin = "exclusive-user";

    /// <summary>The journal entry of the user the command created.</summary>
    internal static (string ResourceId, string Tenant, string Source, string Actor, long Revision) CreatedEntry(
        string id
    ) => (id, "tenant", "idp", "host-admin", 1L);

    internal static async Task<ScimCreationSource> ReadSourceAsync(
        DbContext db,
        CancellationToken cancellationToken
    )
    {
        var users = await db
            .Set<ScimUser>()
            .AsNoTracking()
            .CountAsync(cancellationToken);

        var journal = await db
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return new ScimCreationSource(
            users,
            journal
                .Select(entry => (entry.ResourceId, entry.TenantId, entry.SourceId, entry.ActorId, entry.Revision))

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());
    }

    /// <summary>
    /// Runs the host admin command; a denied creator tries without a token and with a reader token, and is denied
    /// when both attempts are refused as unauthorized.
    /// </summary>
    internal static async Task<ScimCreationAttempt> CreateAsync<TContext>(
        EfScimStore<TContext> store,
        bool allowed,
        CancellationToken cancellationToken
    )
        where TContext : DbContext
    {
        var adminToken = RandomNumberGenerator.GetBytes(32);
        var readerToken = RandomNumberGenerator.GetBytes(32);
        var command = new HostAdminCommand(store, adminToken, readerToken);
        if (!allowed)
        {
            var anonymous =
                await Record.ExceptionAsync(() => command.CreateAsync([], ExclusiveLogin, cancellationToken));

            var reader = await Record.ExceptionAsync(() => command.CreateAsync(
                readerToken,
                ExclusiveLogin,
                cancellationToken));

            return new ScimCreationAttempt(
                null,
                anonymous is UnauthorizedAccessException && reader is UnauthorizedAccessException);
        }

        var created = await command.CreateAsync(adminToken, ExclusiveLogin, cancellationToken);

        return new ScimCreationAttempt(
            created
                .Resource
                .GetProperty("id")
                .GetString(),
            false);
    }

    private sealed class HostAdminCommand
    {
        private readonly byte[] _adminToken;
        private readonly byte[] _readerToken;
        private readonly IScimResourceService _writer;

        public HostAdminCommand(
            IScimResourceService writer,
            byte[] adminToken,
            byte[] readerToken
        )
        {
            _writer = writer;
            _adminToken = adminToken;
            _readerToken = readerToken;
        }

        internal Task<ScimResourceSnapshot> CreateAsync(
            byte[] suppliedToken,
            string login,
            CancellationToken cancellationToken
        )
        {
            var principal = Authenticate(suppliedToken);
            if (principal.Identity?.IsAuthenticated != true
                || !principal.IsInRole("create-account"))
            {
                throw new UnauthorizedAccessException();
            }

            var name = principal.Identity.Name ?? throw new InvalidOperationException("The principal has no name.");
            var scope = new ScimProvisioningScope("tenant", "idp", name);
            var type = ScimIdentityResourceTypes.User;
            var input = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { type.BaseSchema.Id },
                        userName = login,
                        active = true,
                    }),
                type);

            return _writer.CreateAsync(scope, type, input, cancellationToken);
        }

        private ClaimsPrincipal Authenticate(
            byte[] suppliedToken
        )
        {
            var admin = CryptographicOperations.FixedTimeEquals(suppliedToken, _adminToken);
            if (!admin
                && !CryptographicOperations.FixedTimeEquals(suppliedToken, _readerToken))
            {
                return new ClaimsPrincipal(new ClaimsIdentity());
            }

            return new ClaimsPrincipal(
                new ClaimsIdentity(
                    [
                        new Claim(
                            ClaimTypes.Name,
                            admin
                                ? "host-admin"
                                : "auditor"),
                        new Claim(
                            ClaimTypes.Role,
                            admin
                                ? "create-account"
                                : "read-account"),
                    ],
                    "host-identity-provider"));
        }
    }
}
