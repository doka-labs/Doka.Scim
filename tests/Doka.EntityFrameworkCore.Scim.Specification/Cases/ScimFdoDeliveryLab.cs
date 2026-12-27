using System.Linq.Expressions;
using Doka.AspNetCore.Scim.Credentials;
using Doka.Scim.Protocol.Credentials;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A host that hands FDO ownership vouchers to an owner through the delivery outbox; the first commit that adds a
/// transfer is interrupted, so the voucher may reach the owner only from a committed device.
/// </summary>
internal sealed partial class ScimFdoDeliveryLab : IAsyncDisposable
{
    internal const string Voucher = "-----BEGIN OWNERSHIP VOUCHER-----\nAQIDBAUG\n-----END OWNERSHIP VOUCHER-----";
    internal const string VoucherBody = "AQIDBAUG";

    private const string Fdo = "urn:ietf:params:scim:schemas:extension:fido-device-onboard:2.0:Device";
    private readonly CancellationToken _cancellationToken;

    private readonly ServiceProvider _host;

    private ScimFdoDeliveryLab(
        ServiceProvider host,
        InterruptFirstCommit interruption,
        Owner owner,
        ScimFdoLabSettings settings,
        CancellationToken cancellationToken
    )
    {
        _host = host;
        Settings = settings;
        Interruption = interruption;
        DeliveryOwner = owner;
        _cancellationToken = cancellationToken;
    }

    internal static ScimProvisioningScope Scope { get; } = new("tenant", "network", "provisioner");

    private static ScimResourceTypeDefinition Type => ScimDeviceResourceTypes.Device;

    internal InterruptFirstCommit Interruption { get; }

    internal ScimFdoLabSettings Settings { get; }

    internal Owner DeliveryOwner { get; }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    internal static async Task<ScimFdoDeliveryLab> StartAsync(
        Action<DbContextOptionsBuilder> configure,
        CancellationToken cancellationToken,
        ScimFdoLabSettings? settings = null
    )
    {
        settings ??= new ScimFdoLabSettings();
        var interruption = new InterruptFirstCommit();
        var owner = settings.OwnerRecovers
            ? new RecoveringOwner
            {
                Importing = settings.Importing,
                Authorizing = settings.Authorizing,
            }
            : new Owner
            {
                Importing = settings.Importing,
                Authorizing = settings.Authorizing,
            };

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(settings.HostKeys ?? settings.Keys);
        services.AddSingleton<IScimDeviceCredentialProtection, ScimDeviceCredentialProtection>();
        services.AddSingleton(
            settings.TransferProtection ?? new ScimFdoTransferProtection(settings.HostKeys ?? settings.Keys));

        services.AddDbContext<Host>(builder =>
        {
            configure(builder);
            builder.UseQueryTrackingBehavior(settings.Tracking);
            builder.AddInterceptors(interruption);
        });

        services.AddSingleton<TimeProvider>(settings.Clock);
        services.AddScimResourceStore<Host>("Device_");
        services.AddSingleton<ScimJournalPolicy, ReleaseOrdinaryValues>();
        if (owner is RecoveringOwner recovering)
        {
            services.AddSingleton(recovering);
            foreach (var route in Routes(settings))
            {
                services.AddScimFdoOwner<Host, RecoveringOwner>(route, settings.Delivery);
            }
        }
        else
        {
            services.AddSingleton(owner);
            foreach (var route in Routes(settings))
            {
                services.AddScimFdoOwner<Host, Owner>(route, settings.Delivery);
            }
        }

        var host = services.BuildServiceProvider();
        await using (var creation = host.CreateAsyncScope())
        {
            await creation
                .ServiceProvider
                .GetRequiredService<Host>()
                .Database
                .EnsureCreatedAsync(cancellationToken);
        }

        return new ScimFdoDeliveryLab(host, interruption, owner, settings, cancellationToken);
    }

    internal async Task<ScimResourceSnapshot> CreateAsync(
        ScimProvisioningScope scope,
        bool second = false
    )
    {
        await using var create = _host.CreateAsyncScope();

        return await create
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .CreateAsync(scope, TypeOf(second), Body(Voucher, TypeOf(second)), _cancellationToken);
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

    /// <summary>Runs one pass of the Device route, or of the second route.</summary>
    internal async Task<ScimDeliveryProgress> DispatchAsync(
        bool second = false
    )
    {
        await using var dispatch = _host.CreateAsyncScope();

        return await dispatch
            .ServiceProvider
            .GetServices<IScimDeliveryRegistration>()
            .ElementAt(
                second
                    ? 1
                    : 0)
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

    /// <summary>Adds unconfirmed transfers of the same route that carry an envelope until the deadline.</summary>
    internal async Task AddTransfersAsync(
        int count,
        DateTimeOffset expires
    )
    {
        await using var scope = _host.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<EfScimStore<Host>>();
        await store.RunMutationAsync(
            Scope,
            (session, _) =>
            {
                for (var index = 0; index < count; index++)
                {
                    session.Approve(
                        store.Context.Add(
                            new ScimFdoTransferRecord
                            {
                                OperationId = Guid
                                    .NewGuid()
                                    .ToString(),
                                Tenant = Scope.TenantId,
                                Source = Scope.SourceId,
                                Actor = Scope.ActorId,
                                ResourceId = "device-" + index.ToString(CultureInfo.InvariantCulture),
                                Owner = "fdo-owner",
                                Mapping = "voucher",
                                Pipeline = Route(Settings)
                                    .Pipeline,
                                Generation = 2,
                                AcceptedTicks = expires.UtcTicks,
                                PolicyRevision = "1",

                                // WHY: Distinct deadlines give every cleanup query the same order.
                                ExpiresTicks = expires.UtcTicks - index,
                                Envelope = [1],
                                Revision = 1,
                            }));
                }

                return Task.FromResult(true);
            },
            null,
            _cancellationToken);
    }

    internal async Task<int> CountEnvelopesAsync()
    {
        await using var check = _host.CreateAsyncScope();

        return await check
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimFdoTransferRecord>()
            .CountAsync(row => row.Envelope != null, _cancellationToken);
    }

    /// <summary>Leaves the stored delivery message unconfirmed, as a crash before its acknowledgement does.</summary>
    internal async Task ReopenMessageAsync()
    {
        await using var repair = _host.CreateAsyncScope();
        await repair
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimDeliveryMessage>()
            .ExecuteUpdateAsync(
                row => row.SetProperty(message => message.State, ScimDeliveryState.Unknown),
                _cancellationToken);
    }

    internal Task<ScimFdoTransferRecord> ReadTransferAsync() => ReadSingleAsync<ScimFdoTransferRecord>();

    internal Task<ScimJournalEntry> ReadJournalAsync() => ReadSingleAsync<ScimJournalEntry>();

    internal Task<ScimDeliveryMessage> ReadMessageAsync() => ReadSingleAsync<ScimDeliveryMessage>();

    internal Task<ScimDeviceCredentialRecord> ReadCredentialAsync() => ReadSingleAsync<ScimDeviceCredentialRecord>();

    private async Task<T> ReadSingleAsync<T>(
        Expression<Func<T, bool>>? filter = null
    )
        where T : class
    {
        await using var check = _host.CreateAsyncScope();

        return await check
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<T>()
            .AsNoTracking()
            .SingleAsync(filter ?? (_ => true), _cancellationToken);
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
    internal class Owner : IScimFdoOwner
    {
        private readonly List<(string MessageId, string Voucher)> _imports = [];

        private int _authorizations;

        /// <summary>Gets the action that runs at each authorization with its number, from one.</summary>
        internal Action<int>? Authorizing { get; init; }

        /// <summary>Gets what the owner does with an import, given its number; null confirms it.</summary>
        internal Func<int, CancellationToken, Task<ScimFdoOwnerResult?>>? Importing { get; init; }

        internal IReadOnlyList<(string MessageId, string Voucher)> Imports => _imports;

        internal Guid Proof { get; } = Guid.NewGuid();

        internal bool Authorized { get; set; } = true;

        /// <summary>Whether the next imports end with an exception after the voucher arrived.</summary>
        internal bool Fails { get; set; }

        /// <summary>Changes the matching receipt of a confirmed import.</summary>
        internal Func<ScimVerifiedTargetEffect, ScimVerifiedTargetEffect?> Receipt { get; set; } = receipt => receipt;

        /// <summary>The outcome of the next imports; only a confirmed one carries a receipt.</summary>
        internal ScimTargetOutcome Outcome { get; set; } = ScimTargetOutcome.Confirmed;

        public bool CanRepeatUnknown { get; set; } = true;

        public Task<bool> IsAuthorizedAsync(
            ScimTargetOperation operation,
            CancellationToken cancellationToken
        )
        {
            Authorizing?.Invoke(Interlocked.Increment(ref _authorizations));

            return Task.FromResult(
                Authorized
                && operation.Tenant == Scope.TenantId
                && operation.Source == Scope.SourceId
                && operation is { Target: "fdo-owner", Mapping: "voucher", Generation: 2 });
        }

        public async Task<ScimFdoOwnerResult> ImportAsync(
            ScimTargetOperation operation,
            ReadOnlyMemory<byte> voucherPem,
            CancellationToken cancellationToken
        )
        {
            _imports.Add((operation.MessageId, Encoding.UTF8.GetString(voucherPem.Span)));
            if (Importing is not null
                && await Importing(_imports.Count, cancellationToken) is { } result)
            {
                return result;
            }

            if (Fails)
            {
                throw new IOException("Synthetic owner failure.");
            }

            var receipt = new ScimVerifiedTargetEffect(operation.MessageId, operation.Sequence, Proof);

            return new ScimFdoOwnerResult(
                Outcome,
                Outcome == ScimTargetOutcome.Confirmed
                    ? Receipt(receipt)
                    : null);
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
