namespace Doka.EntityFrameworkCore.Scim;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class ScimCreateSession : IResettableService
{
    private readonly Dictionary<object, ApprovedEntry> _approved = new(ReferenceEqualityComparer.Instance);

    private readonly List<Func<CancellationToken, Task>> _asyncCommitChecks = [];

    private readonly Dictionary<ScimJournalEntry, List<ScimJournalMappingLink>> _deviceDecisions = [];
    private int _busy;
    private bool _canEnd;
    private bool _canSave;
    private bool _quarantined;
    private Guid? _transactionId;

    internal ScimAsyncExecution? AsyncExecution { get; set; }

    internal string OperationId { get; private set; } = string.Empty;

    internal Dictionary<string, HashSet<string>> PrivateAttributeClaims { get; } = new(StringComparer.Ordinal);

    internal bool RolledBack { get; set; }

    /// <summary>
    ///     Names the transaction that holds the stored text order and found it equal to the configured one.
    /// </summary>
    internal Guid? TextOrderTransaction { get; set; }

    internal HashSet<string> ReservationKeys { get; } = new(StringComparer.Ordinal);

    internal List<ScimAttributeClaim> AttributeClaims { get; } = [];

    /// <summary>Names the PUT omission rules that supplied a value to the staged replacement.</summary>
    internal List<string> AppliedPutRules { get; } = [];

    /// <summary>Holds the log entries that report staged facts once the unit is committed.</summary>
    internal List<Action> CommitNotices { get; } = [];

    /// <summary>Names the restricting foreign keys around the rows an ownership host staged for deletion.</summary>
    internal List<ScimOwnedDeletionRestriction> OwnedDeletionRestrictions { get; } = [];

    internal ScimUser? NameClaim { get; private set; }

    internal bool HostMappingStarted { get; private set; }

    internal bool IsQuarantined => _quarantined;

    public void ResetState()
    {
        Finish();
        _quarantined = false;
        AsyncExecution = null;
    }

    public Task ResetStateAsync(
        CancellationToken cancellationToken = default
    )
    {
        ResetState();
        return Task.CompletedTask;
    }

    internal event Action? BeforeCommit;

    internal void AddCommitCheck(
        Func<CancellationToken, Task> check
    ) => _asyncCommitChecks.Add(check);

    internal async Task ValidateCommitAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _asyncCommitChecks.Count; index++)
        {
            var check = _asyncCommitChecks[index];
            await check(cancellationToken)
                .ConfigureAwait(false);
        }

        BeforeCommit?.Invoke();
        cancellationToken.ThrowIfCancellationRequested();
    }

    internal void Start()
    {
        ThrowIfQuarantined();
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            throw new InvalidOperationException("The SCIM context already owns an active operation.");
        }

        OperationId = Guid
            .NewGuid()
            .ToString("D");
    }

    internal void Bind(
        IDbContextTransaction transaction
    ) => _transactionId = transaction.TransactionId;

    internal void StageReservation(
        DbContext db,
        ScimIdentityReservation claim
    )
    {
        RequireStagingTransaction(db);
        if (!ReservationKeys.Add(claim.ReservationKey))
        {
            throw ScimIdentityReservation.Collision();
        }

        Approve(db.Add(claim));
    }

    internal void RequireStagingTransaction(
        DbContext db
    )
    {
        if (_transactionId is null
            || _transactionId != db.Database.CurrentTransaction?.TransactionId
            || _canSave)
        {
            throw new InvalidOperationException("The protected record requires its active SCIM write transaction.");
        }
    }

    internal void Approve(
        EntityEntry entry
    )
    {
        if (entry.State == EntityState.Unchanged)
        {
            return;
        }

        if (entry.Entity is ScimUser user
            && (entry.State == EntityState.Added
                || entry.Property(nameof(ScimUser.ScopedNameKey))
                    .IsModified))
        {
            NameClaim = user;
        }

        if (entry.Entity is ScimResourceRecord resource
            && (entry.State == EntityState.Added
                || entry.Property(nameof(resource.Revision))
                    .IsModified))
        {
            resource.PrepareVersionKeys();
            entry.DetectChanges();
        }

        var values = Properties(entry)
            .Select(property => new ExpectedValue(
                property.Metadata,
                Copy(property.CurrentValue),
                Copy(property.OriginalValue),
                property.IsModified))
            .ToArray();

        _approved[entry.Entity] = new ApprovedEntry(entry.State, values);
    }

    private static object? Copy(
        object? value
    ) => value is byte[] bytes
        ? bytes.ToArray()
        : value;

    private static IEnumerable<PropertyEntry> Properties(
        EntityEntry entry
    )
    {
        foreach (var property in entry.Properties)
        {
            yield return property;
        }

        var pending = new Stack<ComplexPropertyEntry>(entry.ComplexProperties);
        while (pending.TryPop(out var complex))
        {
            foreach (var property in complex.Properties)
            {
                yield return property;
            }

            foreach (var nested in complex.ComplexProperties)
            {
                pending.Push(nested);
            }
        }
    }

    internal void RecordDeviceDecision(
        ScimJournalEntry entry,
        ScimJournalMappingLink link
    )
    {
        if (!_deviceDecisions.TryGetValue(entry, out var decisions))
        {
            _deviceDecisions.Add(entry, decisions = []);
        }

        if (decisions.Any(prior
            => prior.Target == link.Target && prior.Mapping == link.Mapping && prior.Service == link.Service))
        {
            throw new InvalidOperationException(
                "The device deletion has duplicate decisions for the same target mapping.");
        }

        decisions.Add(link);
    }

    internal void LinkMappings(
        EntityEntry<ScimJournalEntry> entry,
        IReadOnlyList<ScimJournalMappingLink> links
    )
    {
        if (_deviceDecisions.Remove(entry.Entity, out var decisions))
        {
            links = [.. links, .. decisions];
        }
        else if (entry.Entity.SchemaId == ScimDeviceSchemas.Device.Id
            && entry.Entity.Operation == "delete")
        {
            links =
            [
                .. links,
                new ScimJournalMappingLink("device-unassessed", entry.Entity.OperationId, "device-policy", null, 0),
            ];
        }

        if (links.Count == 0)
        {
            return;
        }

        var property = entry.Property(row => row.MappingLinks);
        if (entry.State != EntityState.Added
            || !_approved.TryGetValue(entry.Entity, out var expected)
            || property.CurrentValue is not null)
        {
            throw new InvalidOperationException(
                "The generated journal correlation entry changed before staging completed.");
        }

        property.CurrentValue = JsonSerializer.Serialize(links);
        var index = Array.FindIndex(expected.Values, value => value.Property == property.Metadata);
        expected.Values[index] = new ExpectedValue(
            property.Metadata,
            property.CurrentValue,
            property.OriginalValue,
            property.IsModified);
    }

    internal async Task FlushComponentAsync(
        DbContext db,
        CancellationToken cancellationToken
    )
    {
        AllowSave();
        try
        {
            await db
                .SaveChangesAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _canSave = false;
        }

        _approved.Clear();
        PrivateAttributeClaims.Clear();
        RolledBack = false;
        ReservationKeys.Clear();
        AttributeClaims.Clear();
        AppliedPutRules.Clear();
        OwnedDeletionRestrictions.Clear();
        NameClaim = null;
        OperationId = Guid
            .NewGuid()
            .ToString("D");
    }

    internal void AllowSave() => _canSave = true;

    internal void AllowTransactionEnd() => _canEnd = true;

    internal void ValidateTransactionEnd(
        Guid transactionId
    )
    {
        if (_transactionId == transactionId
            && !_canEnd)
        {
            throw new InvalidOperationException("The SCIM mapping cannot complete the provider-owned transaction.");
        }
    }

    internal void Quarantine() => _quarantined = true;

    internal void ThrowIfQuarantined()
    {
        if (_quarantined)
        {
            throw new InvalidOperationException("The failed SCIM operation requires a new host context.");
        }
    }

    internal void Finish()
    {
        BeforeCommit = null;
        CommitNotices.Clear();
        _asyncCommitChecks.Clear();
        OperationId = string.Empty;
        _deviceDecisions.Clear();
        RolledBack = false;
        ReservationKeys.Clear();
        AttributeClaims.Clear();
        AppliedPutRules.Clear();
        OwnedDeletionRestrictions.Clear();
        PrivateAttributeClaims.Clear();
        NameClaim = null;
        HostMappingStarted = false;
        TextOrderTransaction = null;
        _canSave = false;
        _canEnd = false;
        _approved.Clear();
        _transactionId = null;
        Volatile.Write(ref _busy, 0);
    }

    internal void BeginHostMapping() => HostMappingStarted = true;
}
