using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>The accounts and grants of the test application, next to the SCIM tables.</summary>
internal sealed class ScimAccountLabDb : DbContext
{
    public ScimAccountLabDb(
        DbContextOptions<ScimAccountLabDb> options
    ) : base(options) { }

    internal DbSet<ScimLabAccount> Accounts => Set<ScimLabAccount>();
    internal DbSet<ScimLabGrant> Grants => Set<ScimLabGrant>();

    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        modelBuilder.Entity<ScimLabAccount>(account =>
        {
            account.ToTable("LabAccounts");
            account.HasKey(row => row.Key);
            account
                .Property(row => row.Key)
                .HasMaxLength(100);

            account.Ignore(row => row.Tags);
            account
                .Property(row => row.Version)
                .IsConcurrencyToken();
        });

        modelBuilder.Entity<ScimLabGrant>(grant =>
        {
            grant.ToTable("LabGrants");
            grant
                .Property(row => row.Account)
                .HasMaxLength(100);

            grant
                .Property(row => row.Right)
                .HasMaxLength(100);

            grant
                .HasIndex(row => new
                {
                    row.Account,
                    row.Right,
                    row.Local,
                })
                .IsUnique();
        });
    }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ScimLabAccount
{
    public string Key { get; init; } = string.Empty;
    public bool Administrative { get; set; }
    public bool Effective { get; set; }
    public bool Locked { get; set; }
    public bool Marker { get; set; }
    public string? Title { get; set; }
    public string? Note { get; set; }
    public int Score { get; set; }
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the version that every cooperating writer of the account advances.</summary>
    public int Version { get; set; }

    /// <summary>Gets or sets a list that only the projections carry; the table does not store it.</summary>
    public IReadOnlyList<string>? Tags { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ScimLabGrant
{
    public int Id { get; init; }
    public string Account { get; init; } = string.Empty;
    public string Right { get; init; } = string.Empty;

    /// <summary>Gets or sets whether the application granted the right itself.</summary>
    public bool Local { get; set; }
}

/// <summary>Binds SCIM users to the accounts of the test application and applies the projections to them.</summary>
internal sealed class ScimAccountLabHost : IScimAccountHost<ScimAccountLabDb>,
    IScimAccountOwnershipHost<ScimAccountLabDb>
{
    /// <summary>Gets or sets the account every user resolves to; null leaves users unlinked.</summary>
    internal string? Resolves { get; set; } = "main";

    /// <summary>Gets the names of accounts that the application created for the current write.</summary>
    internal HashSet<string> Created { get; } = new(StringComparer.Ordinal);

    internal HashSet<string> Suppressed { get; } = new(StringComparer.Ordinal);
    internal bool SuppressAll { get; set; }

    /// <summary>Gets the host operations that the current actor may not run.</summary>
    internal HashSet<string> Denied { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets whether the application cannot prove that SCIM owns a withdrawn right.</summary>
    internal bool RefuseWithdrawal { get; set; }

    /// <summary>Gets or sets work of the application that fails or waits before a projection is applied.</summary>
    internal Func<ScimAccountProjection, Task>? Applying { get; set; }

    /// <summary>Gets or sets the profile whose fields the application assigns.</summary>
    internal ScimProfileProjection<ScimLabAccount>? Profile { get; set; }

    internal List<ScimAccountProjection> Applied { get; } = [];
    internal List<ScimAccountProjection> Transfers { get; } = [];

    public Task<ScimAccountIdentity?> ResolveAsync(
        ScimAccountLabDb db,
        ScimProvisioningScope scope,
        string target,
        string userId,
        CancellationToken cancellationToken
    ) => Task.FromResult(
        Resolves is { } key
            ? new ScimAccountIdentity(key, "incarnation-1")
            : null);

    public async Task<ScimLocalAccount> ReadAsync(
        ScimAccountLabDb db,
        ScimProvisioningScope scope,
        string target,
        ScimAccountIdentity account,
        CancellationToken cancellationToken
    )
    {
        var row = await db
            .Accounts
            .AsNoTracking()
            .SingleAsync(item => item.Key == account.Key, cancellationToken);

        return new ScimLocalAccount(
            row.Administrative,
            row.Locked,
            Created.Contains(account.Key),
            Suppressed,
            SuppressAll);
    }

    public Task AuthorizeAsync(
        ScimAccountLabDb db,
        ScimProvisioningScope scope,
        string target,
        string operation,
        string? userId,
        ScimAccountIdentity? account,
        CancellationToken cancellationToken
    ) => Denied.Contains(operation)
        ? throw new UnauthorizedAccessException()
        : Task.CompletedTask;

    public async Task ApplyAsync(
        ScimAccountLabDb db,
        ScimProvisioningScope scope,
        ScimAccountProjection projection,
        CancellationToken cancellationToken
    )
    {
        if (Applying is { } applying)
        {
            await applying(projection);
        }

        if (RefuseWithdrawal && projection.RemoveProviderRights.Count > 0)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                null,
                "The application cannot prove that SCIM owns the withdrawn right.");
        }

        lock (Applied)
        {
            Applied.Add(projection);
        }

        var key = projection.Account.Key;
        var account = await db
            .Accounts
            .AsTracking()
            .SingleAsync(row => row.Key == key, cancellationToken);

        account.Version++;
        account.Administrative = projection.HandoverStatus ?? account.Administrative;
        account.Effective = projection.EffectiveActive ?? account.Effective;
        account.Marker |= projection.SignalDeletionMarker;
        foreach (var field in projection.ProfileFields)
        {
            var profile = Profile ?? throw new InvalidOperationException("A profile effect needs the profile.");
            profile.ApplyEffect(account, field, (row, _) => row.Title = "local");
        }

        var kept = projection.TransferProviderRights;
        foreach (var right in projection.RemoveProviderRights.Except(kept, StringComparer.Ordinal))
        {
            db.Remove(
                await db
                    .Grants
                    .AsTracking()
                    .SingleAsync(row => row.Account == key && row.Right == right && !row.Local, cancellationToken));
        }

        foreach (var right in projection.AddProviderRights)
        {
            db.Add(
                new ScimLabGrant
                {
                    Account = key,
                    Right = right,
                });
        }
    }

    public Task<bool> TryStageOwnedDeletionAsync(
        ScimAccountLabDb db,
        ScimProvisioningScope scope,
        ScimAccountProjection projection,
        CancellationToken cancellationToken
    ) => Task.FromResult(false);

    public async Task TransferRightsAsync(
        ScimAccountLabDb db,
        ScimProvisioningScope scope,
        ScimAccountProjection projection,
        CancellationToken cancellationToken
    )
    {
        Transfers.Add(projection);
        var key = projection.Account.Key;
        var grants = await db
            .Grants
            .AsTracking()
            .Where(row => row.Account == key && !row.Local && projection.TransferProviderRights.Contains(row.Right))
            .ToListAsync(cancellationToken);

        foreach (var grant in grants)
        {
            grant.Local = true;
        }
    }
}

/// <summary>The account of a separate application that receives the effects through the outbox.</summary>
internal sealed class ScimLabTargetAccount
{
    internal bool Effective { get; set; }
    internal bool Locked { get; set; }
    internal bool Marker { get; set; }
    internal HashSet<string> Rights { get; } = new(StringComparer.Ordinal);
    internal HashSet<string> LocalRights { get; } = new(StringComparer.Ordinal);
    internal long Sequence { get; set; }
}

/// <summary>
///     A recipient that follows the delivery contract: it applies the messages of an account in their sequence, skips a
///     message that it has already passed, and lets its own lock win.
/// </summary>
internal sealed class ScimAccountRecipient : IScimTargetReceiver, IScimAccountDeliveryProof
{
    internal Dictionary<string, ScimLabTargetAccount> Accounts { get; } = new(StringComparer.Ordinal);
    internal List<(ScimTargetOperation Operation, JsonElement Payload)> Received { get; } = [];

    /// <summary>Gets or sets whether the application is out of reach.</summary>
    internal bool Unavailable { get; set; }

    /// <summary>Gets or sets whether the answer to the next message is lost after the message was applied.</summary>
    internal bool Interrupted { get; set; }

    /// <summary>Gets or sets work that runs while a message is on its way.</summary>
    internal Func<Task>? Delivering { get; set; }

    public Task<long?> ObserveFenceAsync(
        string stream,
        ScimAccountIdentity identity,
        CancellationToken cancellationToken
    ) => Task.FromResult<long?>(Accounts[identity.Key].Sequence);

    public Task<Guid?> ConfirmEffectAsync(
        ScimTargetOperation operation,
        string incarnation,
        CancellationToken cancellationToken
    ) => Task.FromResult<Guid?>(
        Received.Any(item => item.Operation == operation)
            ? Guid.NewGuid()
            : null);

    public bool CanRepeatUnknown => true;

    public Task<bool> IsAuthorizedAsync(
        ScimTargetOperation operation,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    ) => Task.FromResult(true);

    public async Task<ScimTargetResult> DeliverAsync(
        ScimTargetOperation operation,
        JsonElement values,
        CancellationToken cancellationToken
    )
    {
        if (Unavailable)
        {
            return new ScimTargetResult(ScimTargetOutcome.Transient);
        }

        if (Delivering is { } delivering)
        {
            await delivering();
        }

        Received.Add((operation, values.Clone()));
        Apply(operation, values);
        if (Interrupted)
        {
            Interrupted = false;

            return new ScimTargetResult(ScimTargetOutcome.Unknown);
        }

        return new ScimTargetResult(ScimTargetOutcome.Confirmed);
    }

    /// <summary>Applies a message, for example a late copy of an earlier one.</summary>
    internal void Apply(
        ScimTargetOperation operation,
        JsonElement values
    )
    {
        var account = Accounts[values
            .GetProperty("account")
            .GetRequiredString()];

        if (operation.Sequence <= account.Sequence)
        {
            return;
        }

        account.Sequence = operation.Sequence;
        if (values.GetProperty("effectiveActive") is { ValueKind: not JsonValueKind.Null } effective)
        {
            account.Effective = effective.GetBoolean() && !account.Locked;
        }

        account.Marker |= values
            .GetProperty("signalDeletionMarker")
            .GetBoolean();

        account.Rights.UnionWith(Texts(values, "addProviderRights"));
        account.Rights.ExceptWith(Texts(values, "removeProviderRights"));
        account.LocalRights.UnionWith(Texts(values, "transferProviderRights"));
    }

    private static IEnumerable<string> Texts(
        JsonElement values,
        string name
    ) => values.TryGetProperty(name, out var list)
        ? list
            .EnumerateArray()
            .Select(item => item.GetRequiredString())
        : [];
}
