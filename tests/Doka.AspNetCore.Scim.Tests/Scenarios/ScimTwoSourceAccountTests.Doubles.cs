using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.AspNetCore.Scim.Tests.Scenarios;

public sealed partial class ScimTwoSourceAccountTests
{
    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }

        public DbSet<Account> Accounts => Set<Account>();
        public DbSet<Right> Rights => Set<Right>();
    }

    private sealed class Right
    {
        public required string Id { get; init; }
    }

    private sealed class Account
    {
        public required string Id { get; init; }
        public required string Incarnation { get; init; }
        public string? Name { get; init; }
        public string? Cost { get; init; }
        public string? Department { get; init; }
        public bool Effective { get; set; }
        public bool SecurityLocked { get; init; }
        public bool LocalRight { get; init; }
    }

    private sealed class Binding : IScimAccountHost<Host>
    {
        private readonly HashSet<(string Source, string User)> _approved = [];
        private readonly ScimProfileProjection<Account> _fields;

        public Binding(
            ScimProfileProjection<Account> fields
        )
        {
            _fields = fields;
        }

        internal bool ResolvesEveryUser { get; set; }

        public Task<ScimAccountIdentity?> ResolveAsync(
            Host db,
            ScimProvisioningScope scope,
            string target,
            string userId,
            CancellationToken cancellationToken
        ) => Task.FromResult(
            ResolvesEveryUser
                ? s_account
                : null);

        public async Task<ScimLocalAccount> ReadAsync(
            Host db,
            ScimProvisioningScope scope,
            string target,
            ScimAccountIdentity account,
            CancellationToken cancellationToken
        )
        {
            var local = await db.Accounts.SingleAsync(
                row => row.Id == account.Key && row.Incarnation == account.Incarnation,
                cancellationToken);

            return new ScimLocalAccount(false, local.SecurityLocked);
        }

        public Task AuthorizeAsync(
            Host db,
            ScimProvisioningScope scope,
            string target,
            string operation,
            string? userId,
            ScimAccountIdentity? account,
            CancellationToken cancellationToken
        )
        {
            if (scope.ActorId != "link-admin"
                || scope.TenantId
                != (scope.SourceId == Csv
                    ? FinanceTenant
                    : "tenant")
                || target != Target
                || (operation == "link"
                    && (account != s_account || userId is null || !_approved.Contains((scope.SourceId, userId)))))
            {
                throw new UnauthorizedAccessException();
            }

            return Task.CompletedTask;
        }

        public async Task ApplyAsync(
            Host db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        )
        {
            var local = await db.Accounts.SingleAsync(
                row => row.Id == projection.Account.Key && row.Incarnation == projection.Account.Incarnation,
                cancellationToken);

            foreach (var field in projection.ProfileFields)
            {
                _fields.ApplyEffect(local, field, (_, _) => { });
            }

            if (projection.EffectiveActive.HasValue)
            {
                local.Effective = projection.EffectiveActive.Value;
            }

            foreach (var right in projection.AddProviderRights)
            {
                db.Rights.Add(new Right { Id = right });
            }

            foreach (var right in projection.RemoveProviderRights)
            {
                db.Rights.Remove(await db.Rights.SingleAsync(row => row.Id == right, cancellationToken));
            }
        }

        internal void Allow(
            string source,
            string user
        ) => _approved.Add((source, user));
    }

    private sealed class Access : IScimProvisioningAccessResolver
    {
        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        )
        {
            var name = caller.Identity?.Name;
            var source = name switch
            {
                "directory-client" => Base,
                "finance-client" or Journey.CsvWriter or Journey.CsvIntruder => Csv,
                _ => null,
            };

            return ValueTask.FromResult(
                source is null || name is null
                    ? null
                    : new ScimProvisioningAccess(
                        new ScimProvisioningScope(
                            source == Csv
                                ? FinanceTenant
                                : "tenant",
                            source,
                            name),
                        new Uri("https://source.example/scim"),
                        _ => true,
                        (_, _) => true,
                        (_, field) => name != Journey.CsvIntruder && CanWrite(name, field),
                        new ScimSearchGrant(null, "source-reader")));
        }

        // WHY: The finance file may write only what its records carry: the login, its key and the cost center.
        private static bool CanWrite(
            string caller,
            string field
        ) => caller != Journey.CsvWriter || field is "userName" or "externalId" or "costCenter";
    }
}
