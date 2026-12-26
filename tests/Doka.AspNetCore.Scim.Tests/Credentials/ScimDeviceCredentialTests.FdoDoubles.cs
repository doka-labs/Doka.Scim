using System.ComponentModel.DataAnnotations;
using Doka.AspNetCore.Scim.Credentials;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Credentials;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimDeviceCredentialTests
{
    private sealed class ProcessorHost : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly ServiceProvider _container;
        private readonly AsyncServiceScope _lifetime;

        private ProcessorHost(
            SqliteConnection connection,
            IScimFdoVoucherProcessor processor,
            bool overrideFirst
        )
        {
            _connection = connection;
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IDataProtectionProvider>(new ScimReplaceableKeyRing());
            services.AddSingleton<IScimDeviceCredentialProtection, ScimDeviceCredentialProtection>();
            services.AddDbContext<PrimaryStore>(o => o.UseSqlite(connection, sqlite => sqlite.UseScim()));
            services.AddScimResourceStore<PrimaryStore>();
            if (overrideFirst)
            {
                services.AddSingleton(processor);
            }

            services.AddScimFdoOwner<PrimaryStore, BoundOwner>(
                new ScimFdoOwnerRoute("tenant", "network", "first-owner", "handoff", 1));

            if (!overrideFirst)
            {
                services.AddSingleton(processor);
            }

            _container = services.BuildServiceProvider();
            _lifetime = _container.CreateAsyncScope();
            Db = _lifetime.ServiceProvider.GetRequiredService<PrimaryStore>();
            Writer = _lifetime.ServiceProvider.GetRequiredService<EfScimStore<PrimaryStore>>();
        }

        internal DbContext Db { get; }
        internal EfScimStore<PrimaryStore> Writer { get; }

        public async ValueTask DisposeAsync()
        {
            await _lifetime.DisposeAsync();
            await _container.DisposeAsync();
            await _connection.DisposeAsync();
        }

        internal static async Task<ProcessorHost> StartAsync(
            IScimFdoVoucherProcessor processor,
            bool overrideFirst,
            CancellationToken cancellationToken
        )
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync(cancellationToken);
            var host = new ProcessorHost(connection, processor, overrideFirst);
            await host.Db.Database.EnsureCreatedAsync(cancellationToken);

            return host;
        }
    }

    private sealed class DenyingProcessor : IScimFdoVoucherProcessor
    {
        internal int Calls { get; private set; }

        public Task StageAsync(
            DbContext context,
            ScimProvisioningScope scope,
            string resourceId,
            ReadOnlyMemory<byte> voucherPem,
            CancellationToken cancellationToken
        )
        {
            Calls++;
            throw new InvalidOperationException("The host denied the voucher.");
        }
    }

    /// <summary>A host component that processes vouchers itself and records the import in its own table.</summary>
    private sealed class AcceptingProcessor : IScimFdoVoucherProcessor
    {
        internal List<string> Vouchers { get; } = [];

        public Task StageAsync(
            DbContext context,
            ScimProvisioningScope scope,
            string resourceId,
            ReadOnlyMemory<byte> voucherPem,
            CancellationToken cancellationToken
        )
        {
            Vouchers.Add(Encoding.UTF8.GetString(voucherPem.Span));
            context.Add(new VoucherImport { DeviceId = resourceId });

            return Task.CompletedTask;
        }
    }

    private sealed class VoucherImport
    {
        [Key]
        [MaxLength(64)]
        public string DeviceId { get; init; } = string.Empty;
    }

    private class PrimaryStore : DbContext
    {
        public PrimaryStore(
            DbContextOptions<PrimaryStore> options
        ) : base(options) { }

        protected PrimaryStore(
            DbContextOptions options
        ) : base(options) { }

        [UsedImplicitly]
        public DbSet<VoucherImport> Imports => Set<VoucherImport>();
    }

    private sealed class RuntimePrimaryStore : PrimaryStore
    {
        public RuntimePrimaryStore(
            DbContextOptions<PrimaryStore> options
        ) : base(options) { }
    }

    private sealed class SecondaryStore : PrimaryStore
    {
        public SecondaryStore(
            DbContextOptions<SecondaryStore> options
        ) : base(options) { }
    }

    private sealed class BoundOwner : IScimFdoOwner
    {
        public Dictionary<string, (string Id, string Voucher)> Received { get; } = new(StringComparer.Ordinal);
        public bool CanRepeatUnknown => true;

        public Task<bool> IsAuthorizedAsync(
            ScimTargetOperation operation,
            CancellationToken cancellationToken
        ) => Task.FromResult(operation is { Source: "network", Tenant: "tenant" });

        public Task<ScimFdoOwnerResult> ImportAsync(
            ScimTargetOperation operation,
            ReadOnlyMemory<byte> voucherPem,
            CancellationToken cancellationToken
        )
        {
            Received.Add(operation.Target, (operation.ResourceId, Encoding.UTF8.GetString(voucherPem.Span)));

            return Task.FromResult(
                new ScimFdoOwnerResult(
                    ScimTargetOutcome.Confirmed,
                    new ScimVerifiedTargetEffect(operation.MessageId, operation.Sequence, Guid.NewGuid())));
        }
    }
}
