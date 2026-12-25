using System.Buffers;

namespace Doka.EntityFrameworkCore.Scim.Specification;

internal sealed partial class ScimManufacturerPolicyLab
{
    internal const string WithTarget = "with-target";
    internal const string WithSharedTarget = "with-shared-target";
    internal const string WithOutboxTarget = "with-outbox-target";

    /// <summary>Stores a grant of the target service for the address, by the authority of the given host.</summary>
    internal async Task<Guid> AddGrantAsync(
        string authority
    )
    {
        var grant = new TargetGrant
        {
            Id = Guid.NewGuid(),
            Service = "aaa",
            Authority = authority,
            Address = Mac,
            Generation = 1,
        };

        Db.Add(grant);
        await Db.SaveChangesAsync(_cancellationToken);
        Db.ChangeTracker.Clear();

        return grant.Id;
    }

    internal async Task RemoveGrantAsync(
        Guid id
    ) => await Db
        .Grants
        .Where(grant => grant.Id == id)
        .ExecuteDeleteAsync(_cancellationToken);

    /// <summary>The device and grant of every staged target effect.</summary>
    internal async Task<(string Device, Guid Binding)[]> ReadEffectsAsync()
    {
        var effects = await Db
            .Effects
            .AsNoTracking()
            .Select(effect => new
            {
                effect.Device,
                effect.Binding,
            })
            .ToListAsync(_cancellationToken);

        return effects
            .Select(effect => (effect.Device, effect.Binding))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    internal Task<ScimDeliveryState[]> ReadDeliveryStatesAsync() => Db
        .Set<ScimDeliveryMessage>()
        .AsNoTracking()
        .Select(row => EF.Property<ScimDeliveryState>(row, "State"))
        .ToArrayAsync(_cancellationToken);

    /// <summary>A receiver that accepts only devices whose staged effect still has its grant.</summary>
    internal Receiver CreateReceiver() => new(Db);

    /// <summary>The delivery operation of the queued outbox device.</summary>
    internal static ScimTargetOperation OutboxOperation(
        string deviceId
    ) => new(
        "qualification",
        "tenant",
        WithOutboxTarget,
        "network-access",
        "Device",
        deviceId,
        1,
        "ble",
        1,
        1,
        "qualification",
        false);

    internal Task<ScimDeliveryProgress> DispatchAsync(
        Receiver receiver
    ) => new EfScimDeliveryDispatcher<Host>(
        Manager,
        Independent.Profile,
        receiver,
        TimeProvider.System,
        new ScimDeliveryOptions()).DispatchAsync(_cancellationToken);

    internal abstract class TargetContext : DbContext
    {
        protected TargetContext(
            DbContextOptions options
        ) : base(options) { }

        public DbSet<TargetGrant> Grants => Set<TargetGrant>();

        public DbSet<TargetEffect> Effects => Set<TargetEffect>();
    }

    internal sealed class Host : TargetContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }

    internal sealed class Shared : TargetContext
    {
        public Shared(
            DbContextOptions<Shared> options
        ) : base(options) { }
    }

    internal sealed class TargetGrant
    {
        public Guid Id { get; init; }

        public string Service { get; init; } = "";

        public string Authority { get; init; } = "";

        public string Address { get; init; } = "";

        public long Generation { get; init; }
    }

    internal sealed class TargetEffect
    {
        public Guid Id { get; init; }

        public string Device { get; init; } = "";

        public Guid Binding { get; init; }

        public long Revision { get; init; }

        public string Source { get; init; } = "";
    }

    /// <summary>A manufacturer target that needs exactly one grant of its service for the Bluetooth address.</summary>
    internal class BoundMapping<TContext> : ScimManufacturerTargetMapping<TContext>
        where TContext : TargetContext
    {
        public BoundMapping(
            string source
        ) : base("tenant", source, "aaa", "network-access", "ble", 1) { }

        protected override bool RequiresEffect(
            ScimResourceSnapshot? before,
            ScimResourceSnapshot? after
        ) => after is not null && after.Resource.TryGetProperty(Ble, out _);

        protected override async Task<IReadOnlyList<ScimManufacturerTargetProof>> ResolveAsync(
            TContext context,
            ScimProvisioningScope scope,
            ScimManufacturerTargetIntent intent,
            ScimResourceSnapshot? before,
            ScimResourceSnapshot? after,
            CancellationToken cancellationToken
        )
        {
            var device = after ?? throw new InvalidOperationException("The target needs the written device.");
            var address = device
                .Resource
                .GetProperty(Ble)
                .GetProperty("deviceMacAddress")
                .GetString();

            var grants = await context
                .Grants
                .AsNoTracking()
                .Where(grant => grant.Service == intent.Service
                    && grant.Address == address
                    && grant.Generation == intent.Generation
                    && (grant.Authority == "host-a" || grant.Authority == "host-b"))
                .ToListAsync(cancellationToken);

            return grants
                .Select(grant => new ScimManufacturerTargetProof(intent, grant.Id, grant.Generation, grant.Id))
                .ToList();
        }

        protected override Task StageEffectAsync(
            TContext context,
            ScimManufacturerTargetProof proof,
            ScimResourceChange change,
            CancellationToken cancellationToken
        )
        {
            context.Effects.Add(
                new TargetEffect
                {
                    Id = Guid.NewGuid(),
                    Device = proof.Intent.ResourceId,
                    Binding = proof.Binding,
                    Source = proof.Intent.Source,
                    Revision = proof.Intent.Revision,
                });

            return Task.CompletedTask;
        }
    }

    /// <summary>A target that also queues the device for delivery through the outbox.</summary>
    internal sealed class Independent : BoundMapping<Host>
    {
        public Independent() : base(WithOutboxTarget) { }

        internal static ScimDeliveryProfile Profile { get; } = new(
            "tenant",
            WithOutboxTarget,
            "network-access",
            "ble",
            1,
            ScimDeviceResourceTypes.Device,
            [new ScimFilterPath(Ble, "deviceMacAddress", null)]);

        protected override async Task StageEffectAsync(
            Host context,
            ScimManufacturerTargetProof proof,
            ScimResourceChange change,
            CancellationToken cancellationToken
        )
        {
            await base.StageEffectAsync(context, proof, change, cancellationToken);
            await new ScimDeliveryMapping<Host>(Profile).StageAsync(
                context,
                new ScimProvisioningScope(proof.Intent.Tenant, proof.Intent.Source, "fixture"),
                change,
                cancellationToken);
        }
    }

    internal sealed class Receiver : IScimTargetReceiver
    {
        private readonly Host _context;

        public Receiver(
            Host context
        )
        {
            _context = context;
        }

        internal bool Delivered { get; private set; }

        public bool CanRepeatUnknown => false;

        public Task<bool> IsAuthorizedAsync(
            ScimTargetOperation operation,
            IReadOnlyList<string> fields,
            CancellationToken cancellationToken
        ) => fields is not [Ble + ":deviceMacAddress"]
            ? Task.FromResult(false)
            : (from effect in _context.Effects.AsNoTracking()
                join grant in _context.Grants.AsNoTracking() on effect.Binding equals grant.Id
                where effect.Device == operation.ResourceId
                    && effect.Revision == operation.ResourceRevision
                    && effect.Source == operation.Source
                    && operation.Tenant == "tenant"
                    && operation.Source == WithOutboxTarget
                    && operation.Target == "network-access"
                    && operation.Mapping == "ble"
                    && grant.Generation == operation.Generation
                select effect.Id).AnyAsync(cancellationToken);

        public Task<ScimTargetResult> DeliverAsync(
            ScimTargetOperation operation,
            JsonElement values,
            CancellationToken cancellationToken
        )
        {
            Delivered = true;
            throw new InvalidOperationException("The revoked service binding reached the receiver.");
        }
    }

    private sealed class LogRecorder : ILoggerProvider, ILogger
    {
        private readonly ConcurrentQueue<string> _entries = new();

        internal IReadOnlyCollection<string> Entries => _entries;

        public IDisposable? BeginScope<TState>(
            TState state
        )
            where TState : notnull => null;

        public bool IsEnabled(
            LogLevel logLevel
        ) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => _entries.Enqueue(formatter(state, exception) + exception);

        public ILogger CreateLogger(
            string categoryName
        ) => this;

        public void Dispose() { }
    }

    /// <summary>An IRK codec that accepts 32 hex digits, optionally behind a fixture prefix.</summary>
    private sealed class Codec : IScimManufacturerIrkCodec
    {
        public int Decode(
            ReadOnlySpan<char> text,
            Span<byte> destination
        )
        {
            if (text.StartsWith("fixture:", StringComparison.Ordinal))
            {
                text = text[8..];
            }

            return text.Length == 32
                && Convert.FromHexString(text, destination, out _, out var count) == OperationStatus.Done
                    ? count
                    : 0;
        }
    }

    private sealed class Access : IScimProvisioningAccessResolver
    {
        private static readonly Uri s_service = new("https://maria.example/scim");

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        )
        {
            var source = caller.Identity?.Name ?? throw new InvalidOperationException("The caller has no source.");
            var tenant = caller.FindFirst(TenantClaim)
                    ?.Value
                ?? throw new InvalidOperationException("The caller has no tenant.");

            return ValueTask.FromResult<ScimProvisioningAccess?>(
                new ScimProvisioningAccess(
                    new ScimProvisioningScope(tenant, source, "device-provisioner"),
                    s_service,
                    _ => true,
                    (_, _) => true,
                    (_, _) => true));
        }
    }
}
