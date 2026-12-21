using Doka.AspNetCore.Scim.Credentials;
using Doka.Scim.Protocol.Credentials;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A host that hands FDO ownership vouchers to an owner through the delivery outbox; the first commit that adds a
/// transfer is interrupted, so the voucher may reach the owner only from a committed device.
/// </summary>
internal sealed class ScimFdoDeliveryLab : IAsyncDisposable
{
    internal const string Voucher = "-----BEGIN OWNERSHIP VOUCHER-----\nAQIDBAUG\n-----END OWNERSHIP VOUCHER-----";
    internal const string VoucherBody = "AQIDBAUG";

    private const string Fdo = "urn:ietf:params:scim:schemas:extension:fido-device-onboard:2.0:Device";
    private readonly ScimResourceInput _body;
    private readonly CancellationToken _cancellationToken;

    private readonly ServiceProvider _host;

    private ScimFdoDeliveryLab(
        ServiceProvider host,
        InterruptFirstCommit interruption,
        Owner owner,
        CancellationToken cancellationToken
    )
    {
        _host = host;
        Interruption = interruption;
        DeliveryOwner = owner;
        _cancellationToken = cancellationToken;
        _body = ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new Dictionary<string, object>
                {
                    ["schemas"] = new[] { Type.BaseSchema.Id, Fdo },
                    ["active"] = true,
                    [Fdo] = new { fdoVoucher = Voucher },
                }),
            Type);
    }

    internal static ScimProvisioningScope Scope { get; } = new("tenant", "network", "provisioner");

    private static ScimResourceTypeDefinition Type => ScimDeviceResourceTypes.Device;

    internal InterruptFirstCommit Interruption { get; }

    internal Owner DeliveryOwner { get; }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    internal static async Task<ScimFdoDeliveryLab> StartAsync(
        Action<DbContextOptionsBuilder> configure,
        CancellationToken cancellationToken
    )
    {
        var interruption = new InterruptFirstCommit();
        var owner = new Owner();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddSingleton<IScimDeviceCredentialProtection, ScimDeviceCredentialProtection>();
        services.AddSingleton<IScimFdoTransferProtection, ScimFdoTransferProtection>();
        services.AddDbContext<Host>(builder =>
        {
            configure(builder);
            builder.AddInterceptors(interruption);
        });

        services.AddScimResourceStore<Host>("Device_");
        services.AddSingleton(owner);
        services.AddSingleton<ScimJournalPolicy, ReleaseOrdinaryValues>();
        services.AddScimFdoOwner<Host, Owner>(
            new ScimFdoOwnerRoute(Scope.TenantId, Scope.SourceId, "fdo-owner", "voucher", 2));

        var host = services.BuildServiceProvider();
        await using (var setup = host.CreateAsyncScope())
        {
            await setup
                .ServiceProvider
                .GetRequiredService<Host>()
                .Database
                .EnsureCreatedAsync(cancellationToken);
        }

        return new ScimFdoDeliveryLab(host, interruption, owner, cancellationToken);
    }

    internal async Task<ScimResourceSnapshot> CreateAsync(
        ScimProvisioningScope scope
    )
    {
        await using var create = _host.CreateAsyncScope();

        return await create
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .CreateAsync(scope, Type, _body, _cancellationToken);
    }

    internal async Task<Exception?> TryCreateAsync(
        ScimProvisioningScope scope
    ) => await Record.ExceptionAsync(() => CreateAsync(scope));

    /// <summary>Lets the first commit fail on the interruption.</summary>
    internal async Task ArrangeInterruptedAsync()
    {
        if (await TryCreateAsync(Scope) is not IOException)
        {
            throw new InvalidOperationException("The first commit was not interrupted.");
        }
    }

    /// <summary>Creates the device after the interrupted first commit.</summary>
    internal async Task<ScimResourceSnapshot> ArrangeCreatedAsync()
    {
        await ArrangeInterruptedAsync();

        return await CreateAsync(Scope);
    }

    /// <summary>Creates the device and delivers its voucher until the outbox is idle.</summary>
    internal async Task<ScimResourceSnapshot> ArrangeDeliveredAsync()
    {
        var created = await ArrangeCreatedAsync();
        while (await DispatchAsync() != ScimDeliveryProgress.Idle) { }

        return created;
    }

    internal async Task<ScimDeliveryProgress> DispatchAsync()
    {
        await using var dispatch = _host.CreateAsyncScope();

        return await dispatch
            .ServiceProvider
            .GetServices<IScimDeliveryRegistration>()
            .Single()
            .Resolve(dispatch.ServiceProvider)
            .DispatchAsync(_cancellationToken);
    }

    internal async Task<ScimResourceSnapshot?> ReadAsync(
        string id
    )
    {
        await using var read = _host.CreateAsyncScope();

        return await read
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .GetAsync(Scope, Type, id, _cancellationToken);
    }

    /// <summary>The number of resources, transfers, credentials, delivery messages and journal entries.</summary>
    internal async Task<int[]> CountRowsAsync()
    {
        await using var check = _host.CreateAsyncScope();
        var db = check.ServiceProvider.GetRequiredService<Host>();

        return
        [
            await db
                .Set<ScimResourceRecord>()
                .CountAsync(_cancellationToken),
            await db
                .Set<ScimFdoTransferRecord>()
                .CountAsync(_cancellationToken),
            await db
                .Set<ScimDeviceCredentialRecord>()
                .CountAsync(_cancellationToken),
            await db
                .Set<ScimDeliveryMessage>()
                .CountAsync(_cancellationToken),
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(_cancellationToken),
        ];
    }

    internal Task<ScimFdoTransferRecord> ReadTransferAsync() => ReadSingleAsync<ScimFdoTransferRecord>();

    internal Task<ScimJournalEntry> ReadJournalAsync() => ReadSingleAsync<ScimJournalEntry>();

    internal Task<ScimDeliveryMessage> ReadMessageAsync() => ReadSingleAsync<ScimDeliveryMessage>();

    internal Task<ScimDeviceCredentialRecord> ReadCredentialAsync() => ReadSingleAsync<ScimDeviceCredentialRecord>();

    private async Task<T> ReadSingleAsync<T>()
        where T : class
    {
        await using var check = _host.CreateAsyncScope();

        return await check
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<T>()
            .AsNoTracking()
            .SingleAsync(_cancellationToken);
    }

    internal sealed class InterruptFirstCommit : DbTransactionInterceptor
    {
        internal bool Fired { get; private set; }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            var addsTransfer = eventData
                .Context
                ?.ChangeTracker
                .Entries<ScimFdoTransferRecord>()
                .Any(entry => entry.State == EntityState.Added);

            if (!Fired
                && addsTransfer == true)
            {
                Fired = true;
                throw new IOException("Synthetic interruption before the source commit.");
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>The FDO owner; it records every voucher it imports.</summary>
    internal sealed class Owner : IScimFdoOwner
    {
        private readonly List<(string MessageId, string Voucher)> _imports = [];

        internal IReadOnlyList<(string MessageId, string Voucher)> Imports => _imports;

        internal Guid Proof { get; } = Guid.NewGuid();

        public bool CanRepeatUnknown => true;

        public Task<bool> IsAuthorizedAsync(
            ScimTargetOperation operation,
            CancellationToken cancellationToken
        ) => Task.FromResult(
            operation.Tenant == Scope.TenantId
            && operation.Source == Scope.SourceId
            && operation is { Target: "fdo-owner", Mapping: "voucher", Generation: 2 });

        public Task<ScimFdoOwnerResult> ImportAsync(
            ScimTargetOperation operation,
            ReadOnlyMemory<byte> voucherPem,
            CancellationToken cancellationToken
        )
        {
            _imports.Add((operation.MessageId, Encoding.UTF8.GetString(voucherPem.Span)));

            return Task.FromResult(
                new ScimFdoOwnerResult(
                    ScimTargetOutcome.Confirmed,
                    new ScimVerifiedTargetEffect(operation.MessageId, operation.Sequence, Proof)));
        }
    }

    private sealed class ReleaseOrdinaryValues : ScimJournalPolicy
    {
        public override bool CaptureValue(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string schemaId,
            string path
        ) => true;
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }
}
