using Doka.AspNetCore.Scim.Credentials;
using Doka.Scim.Protocol.Credentials;
using Doka.Scim.Protocol.Patch;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCustomAttributeSpecification<TServer>
{
    /// <summary>
    /// An asset with never-returned routes whose memo the restricted writer may neither read nor write, and offices
    /// with a write-only internal key; a selector on a protected child needs the selector authority, which a mapping
    /// can revoke while the patch is staged.
    /// </summary>
    private sealed class ListLab : IAsyncDisposable
    {
        internal const string Update = """{"op":"replace","path":"routes[type eq \"work\"].label","value":"changed"}""";

        internal const string Rename = """
            {"op":"replace","path":"routes[value eq \"key-2\"].value","value":"key-3"},
            {"op":"replace","path":"routes[value eq \"key-3\"].label","value":"confirmed"}
            """;

        internal const string CompareMemo =
            """{"op":"replace","path":"routes[memo eq \"secret-work\"].label","value":"forbidden"}""";

        internal const string RemoveWork = """{"op":"remove","path":"routes[type eq \"work\"]"}""";

        internal const string WriteMemo =
            """{"op":"replace","path":"routes[type eq \"work\"].memo","value":"secret-work"}""";

        internal const string NoTarget = """
            {"op":"replace","path":"routes[type eq \"home\"].label","value":"rolled-back"},
            {"op":"replace","path":"routes[type eq \"missing\"].label","value":"x"}
            """;

        internal const string RemoveHome = """
            {"op":"remove","path":"routes[type eq \"home\"]"},
            {"op":"replace","path":"routes[value eq \"key-3\"].label","value":"surviving"}
            """;

        internal const string PrivateChild =
            """{"op":"replace","path":"offices[internalKey eq \"private-b\"].label","value":"matched"}""";

        internal const string RemoveWest = """{"op":"remove","path":"offices[value eq \"west\"]"}""";

        internal const string Revoked =
            """{"op":"replace","path":"offices[internalKey eq \"private-b\"].label","value":"revoked"}""";

        private readonly SelectorAuthority _authority = new();
        private readonly CancellationToken _cancellationToken;

        private readonly DbContext _db;
        private readonly ScimCustomAttributeProtection _protection = new(new EphemeralDataProtectionProvider());
        private readonly RevokingMapping _revocation;
        private readonly EfScimStore<DbContext> _writer;
        private ScimResourceSnapshot? _created;
        private string _storage = string.Empty;

        private ListLab(
            DbContextOptions options,
            CancellationToken cancellationToken
        )
        {
            _db = new DbContext(options);
            _cancellationToken = cancellationToken;
            _revocation = new RevokingMapping(_authority);
            Scope = new ScimProvisioningScope("tenant", "inventory", "operator");
            Restricted = Scope
                .WithReadPolicy((_, path) => path != "routes.memo")
                .WithWritePolicy((_, path) => path != "routes.memo");

            _writer = new EfScimStore<DbContext>(
                _db,
                new ScimUserNamePreparation(),
                TimeProvider.System,
                [],
                resourceMappings: [_revocation],
                customProtection: _protection)
            {
                ProtectedPatchSelectorAuthority = _authority,
            };
        }

        internal ScimProvisioningScope Scope { get; }

        /// <summary>The writer that may neither read nor write the route memo.</summary>
        internal ScimProvisioningScope Restricted { get; }

        internal ScimResourceSnapshot Created => _created
            ?? throw new InvalidOperationException("The asset was not created.");

        internal string? AllowedId => _authority.AllowedId;

        private string Id => Created
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The asset has no id.");

        public ValueTask DisposeAsync() => _db.DisposeAsync();

        internal static async Task<ListLab> StartAsync(
            DbContextOptions options,
            CancellationToken cancellationToken
        )
        {
            var lab = new ListLab(options, cancellationToken);
            await lab._db.Database.EnsureCreatedAsync(cancellationToken);
            var input = ScimResourceInputValidator.Parse(
                """
                    {"schemas":["urn:example:asset"],"routes":[
                    {"type":"home","value":"key-1","label":"A","memo":"secret-home"},
                    {"type":"work","value":"key-2","label":"B","memo":"secret-work"}],
                    "offices":[
                    {"value":"west","label":"a","internalKey":"private-a"},
                    {"value":"east","label":"b","internalKey":"private-b"}]}
                    """u8.ToArray(),
                ScimCustomAttributeValues.ListLab.Type);

            lab._created = await lab._writer.CreateAsync(
                lab.Scope,
                ScimCustomAttributeValues.ListLab.Type,
                input,
                cancellationToken);

            var id = lab.Id;
            var scope = lab.Scope;
            lab._storage = await lab
                ._db
                .Set<ScimResourceRecord>()
                .AsNoTracking()
                .Where(row => row.TenantId == scope.TenantId && row.SourceId == scope.SourceId && row.Id == id)
                .Select(row => row.StorageKey)
                .SingleAsync(cancellationToken);

            return lab;
        }

        /// <summary>The label, value and memo of each stored route, in stored order.</summary>
        internal static (string?, string?, string?)[] Routes(
            JsonElement routes
        ) => routes
            .EnumerateArray()
            .Select(route => (route
                .GetProperty("label")
                .GetString(), route
                .GetProperty("value")
                .GetString(), route
                .GetProperty("memo")
                .GetString()))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        /// <summary>Lets the selector authority compare protected children of this asset.</summary>
        internal void Allow() => _authority.AllowedId = Id;

        /// <summary>Makes the mapping withdraw the selector authority while the next patch is staged.</summary>
        internal void RevokeBeforeCommit() => _revocation.Revoke = true;

        internal async Task<ScimResourceSnapshot> ArrangeChangedAsync()
        {
            Allow();

            return await PatchAsync(Restricted, Update);
        }

        internal async Task<ScimResourceSnapshot> ArrangeRenamedAsync()
        {
            await ArrangeChangedAsync();

            return await PatchAsync(Restricted, Rename);
        }

        internal async Task<ScimResourceSnapshot> ArrangeShiftedAsync()
        {
            Allow();

            return await PatchAsync(Scope, RemoveWest + "," + PrivateChild);
        }

        internal Task<ScimResourceSnapshot> PatchAsync(
            ScimProvisioningScope grant,
            string operations
        ) => _writer.PatchAsync(
            grant,
            ScimCustomAttributeValues.ListLab.Type,
            Id,
            ScimPatchParser.Parse(
                Encoding.UTF8.GetBytes(
                    """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
                    + operations
                    + "]}"),
                ScimCustomAttributeValues.ListLab.Type),
            null,
            _cancellationToken);

        internal async Task<Exception?> TryPatchAsync(
            ScimProvisioningScope grant,
            string operations
        ) => await Record.ExceptionAsync(() => PatchAsync(grant, operations));

        internal Task<byte[]> ReadEnvelopeBytesAsync()
        {
            var storage = _storage;

            return _db
                .Set<ScimPrivateAttributeRecord>()
                .AsNoTracking()
                .Where(row => row.StorageKey == storage)
                .Select(row => row.Envelope)
                .SingleAsync(_cancellationToken);
        }

        /// <summary>Opens the private envelope of the asset.</summary>
        internal async Task<JsonDocument> ReadEnvelopeAsync()
        {
            var binding = new ScimCustomAttributeBinding(
                Scope.TenantId,
                Scope.SourceId,
                Id,
                ScimCustomAttributeValues.ListLab.Type.BaseSchema.Id);

            return JsonDocument.Parse(_protection.Unprotect(binding, await ReadEnvelopeBytesAsync()));
        }

        internal async Task<long> ReadRevisionAsync()
        {
            var asset = await _writer.GetAsync(Scope, ScimCustomAttributeValues.ListLab.Type, Id, _cancellationToken)
                ?? throw new InvalidOperationException("The asset is missing.");

            return asset.Revision;
        }

        internal Task<int> CountJournalAsync()
        {
            var storage = _storage;

            return _db
                .Set<ScimJournalEntry>()
                .CountAsync(entry => entry.StorageKey == storage, _cancellationToken);
        }
    }

    private sealed class SelectorAuthority : IScimProtectedPatchSelectorAuthority
    {
        internal string? AllowedId { get; set; }

        public bool CanCompare(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition resourceType,
            string resourceId,
            string schemaId,
            string attributePath
        ) => scope is { TenantId: "tenant", SourceId: "inventory", ActorId: "operator" }
            && resourceType.Name == "Asset"
            && resourceId == AllowedId
            && schemaId == "urn:example:asset"
            && attributePath is "routes" or "routes.type" or "routes.value" or "offices.internalKey";
    }

    private sealed class RevokingMapping : IScimResourceMapping<DbContext>
    {
        private readonly SelectorAuthority _authority;

        public RevokingMapping(
            SelectorAuthority authority
        )
        {
            _authority = authority;
        }

        internal bool Revoke { get; set; }

        public Task StageAsync(
            DbContext context,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            ScimResourceSnapshot? before,
            ScimResourceSnapshot? after,
            CancellationToken cancellationToken
        )
        {
            if (Revoke)
            {
                _authority.AllowedId = null;
            }

            return Task.CompletedTask;
        }
    }
}
