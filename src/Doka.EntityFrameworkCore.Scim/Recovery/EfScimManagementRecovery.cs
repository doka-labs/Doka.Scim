namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Authorized, restartable resumption of explicitly named administrative decisions, with one transaction per
///     target effect.
/// </summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed partial class EfScimManagementRecovery<TContext>
    where TContext : DbContext
{
    private readonly Dictionary<string, IScimRecoveryArea<TContext>> _areas;

    private readonly TimeProvider _clock;
    private readonly EfScimStore<TContext> _store;

    /// <summary>Creates the recovery on the store of the host.</summary>
    /// <param name="store">The store whose transactions carry the resumed effects.</param>
    /// <param name="areas">The areas that can be resumed, each with a unique name.</param>
    /// <param name="clock">Dates the recorded steps; the system clock when omitted.</param>
    public EfScimManagementRecovery(
        EfScimStore<TContext> store,
        IEnumerable<IScimRecoveryArea<TContext>> areas,
        TimeProvider? clock = null
    )
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(areas);
        _store = store;
        _areas = areas.ToDictionary(area => area.Area, StringComparer.Ordinal);

        _clock = clock ?? TimeProvider.System;
    }

    private TContext Db => _store.Context;

    /// <summary>
    ///     Analyzes a named target against current host grants without accepting an intent or applying changes.
    /// </summary>
    public Task<ScimResumeAnalysis> PreviewAsync(
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        Validate(target);

        return _store.RunObservationAsync(
            scope,
            async (session, unitCancellationToken) =>
            {
                session.BeginHostMapping();
                var area = await AuthorizeAsync(scope, target, unitCancellationToken)
                    .ConfigureAwait(false);

                return await AnalyzeAsync(area, scope, target, null, unitCancellationToken)
                    .ConfigureAwait(false);
            },
            cancellationToken);
    }

    /// <summary>
    ///     Atomically accepts an immutable authorized intent. A retry of the same intent preserves all prior progress.
    /// </summary>
    public async Task AcceptAsync(
        ScimProvisioningScope scope,
        ScimResumeIntent intent,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(intent);
        ArgumentNullException.ThrowIfNull(scope);
        var ordered = OrderedTargets(intent);
        var operation = OperationKey(scope, intent.OperationId);
        var digest = ScimIdentityReservation.KeyFor(operation, intent.ReasonCode, JsonSerializer.Serialize(ordered));
        if (await IsAcceptedAsync(scope, ordered, operation, digest, cancellationToken)
            .ConfigureAwait(false))
        {
            return;
        }

        try
        {
            await _store
                .RunMutationAsync(
                    scope,
                    (session, unitCancellationToken) => StageAcceptanceAsync(
                        session,
                        scope,
                        intent,
                        ordered,
                        operation,
                        digest,
                        unitCancellationToken),
                    null,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is DbUpdateException or EfScimStore<TContext>.RolledBackInventoryConflict)
        {
            if (!await IsAcceptedAsync(scope, ordered, operation, digest, cancellationToken)
                .ConfigureAwait(false))
            {
                throw;
            }
        }
    }

    /// <summary>
    ///     Validates the intent and returns its targets in their canonical order, each decision at most once.
    /// </summary>
    private static ScimResumeTarget[] OrderedTargets(
        ScimResumeIntent intent
    )
    {
        if (intent.OperationId == Guid.Empty
            || !Code(intent.ReasonCode)
            || intent.Targets is not { Count: > 0 })
        {
            throw new ArgumentException(
                "An operation identity, reason code and at least one target are required.",
                nameof(intent));
        }

        var targets = intent.Targets.ToArray();
        foreach (var target in targets)
        {
            Validate(target);
        }

        var ordered = targets
            .OrderBy(Identity, StringComparer.Ordinal)
            .ToArray();

        if (ordered
                .Select(Identity)
                .Distinct(StringComparer.Ordinal)
                .Count()
            != ordered.Length)
        {
            throw new ArgumentException("The same decision cannot occur more than once in an intent.", nameof(intent));
        }

        return ordered;
    }

    private async Task<bool> StageAcceptanceAsync(
        ScimCreateSession session,
        ScimProvisioningScope scope,
        ScimResumeIntent intent,
        ScimResumeTarget[] ordered,
        string operation,
        string digest,
        CancellationToken cancellationToken
    )
    {
        foreach (var target in ordered)
        {
            await AuthorizeAsync(scope, target, cancellationToken)
                .ConfigureAwait(false);
        }

        var now = _clock.GetUtcNow()
            .UtcTicks;

        session.Approve(
            Db.Add(
                new ScimResumeOperation(
                    id: operation,
                    intentDigest: digest,
                    actor: scope.ActorId,
                    reason: intent.ReasonCode)
                {
                    AcceptedAt = now,
                }));

        foreach (var target in ordered)
        {
            var part = new ScimResumePart(
                id: PartKey(operation, target),
                operation: operation,
                target: JsonSerializer.Serialize(target),
                actor: scope.ActorId)
            {
                State = ScimResumeState.Accepted,
                ChangedAt = now,
            };

            session.Approve(Db.Add(part));
            Record(session, part);
        }

        return true;
    }

    /// <summary>
    ///     Reports whether the operation is already accepted; another intent under the same identity conflicts.
    /// </summary>
    private Task<bool> IsAcceptedAsync(
        ScimProvisioningScope scope,
        ScimResumeTarget[] ordered,
        string operation,
        string digest,
        CancellationToken cancellationToken
    ) => _store.RunObservationAsync(
        scope,
        async (_, unitCancellationToken) =>
        {
            foreach (var target in ordered)
            {
                await AuthorizeAsync(scope, target, unitCancellationToken)
                    .ConfigureAwait(false);
            }

            var existing = await Db
                .Set<ScimResumeOperation>()
                .AsNoTracking()
                .SingleOrDefaultAsync(row => row.Id == operation, unitCancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                return false;
            }

            if (existing.IntentDigest != digest)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.Conflict,
                    null,
                    "This operation identity is bound to another recovery intent.");
            }

            return true;
        },
        cancellationToken);

    private async Task<IScimRecoveryArea<TContext>> AuthorizeAsync(
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        CancellationToken cancellationToken
    )
    {
        if (!_areas.TryGetValue(target.Area, out var area))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                null,
                "The named recovery area has no configured adapter.");
        }

        if (!await area
            .CanManageAsync(scope, target, cancellationToken)
            .ConfigureAwait(false))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "The recovery decision is unauthorized.");
        }

        EnsureReadOnly();

        return area;
    }

    private void EnsureReadOnly()
    {
        if (Db.ChangeTracker.HasChanges())
        {
            throw new InvalidOperationException("Recovery authorization and analysis must be read-only.");
        }
    }

    private void Record(
        ScimCreateSession session,
        ScimResumePart part
    ) => session.Approve(
        Db.Add(
            new ScimResumeTransition(
                id: ScimIdentityReservation.KeyFor(part.Id, part.Revision.ToString(CultureInfo.InvariantCulture), ""),
                part: part.Id,
                actor: part.Actor)
            {
                Revision = part.Revision,
                State = part.State,
                Blocker = part.Blocker,
                Receipt = part.Receipt,
                ChangedAt = part.ChangedAt,
            }));

    private static ScimResumeProgress Progress(
        ScimResumePart row,
        ScimResumeTarget target
    ) => new(
        target,
        row.State,
        row.Revision,
        row.Blocker,
        row.Receipt is null
            ? null
            : JsonSerializer.Deserialize<ScimResumeResult>(row.Receipt),
        row.Actor,
        new DateTimeOffset(row.ChangedAt, TimeSpan.Zero));

    private static string OperationKey(
        ScimProvisioningScope scope,
        Guid operation
    ) => ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, operation.ToString("N"));

    private static string Identity(
        ScimResumeTarget target
    ) => ScimIdentityReservation.KeyFor(
        target.Area,
        target.Target,
        ScimIdentityReservation.KeyFor(target.ObjectKey, target.Decision, ""));

    private static string PartKey(
        string operation,
        ScimResumeTarget target
    ) => ScimIdentityReservation.KeyFor(operation, Identity(target), "");

    private static bool Code(
        string? value
    ) => value is { Length: > 0 and <= 128 } && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    private static void Validate(
        ScimResumeTarget target
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!Enum.IsDefined(target.Action)
            || (target.Action == ScimResumeAction.ProvisionReplacement
                && (string.IsNullOrWhiteSpace(target.PreviousIncarnation)
                    || target.PreviousIncarnation == target.Incarnation))
            || (target.Action != ScimResumeAction.ProvisionReplacement && target.PreviousIncarnation is not null)
            || !Code(target.Area)
            || !Code(target.Decision)
            || string.IsNullOrWhiteSpace(target.Target)
            || string.IsNullOrWhiteSpace(target.ObjectKey)
            || string.IsNullOrWhiteSpace(target.Incarnation)
            || string.IsNullOrWhiteSpace(target.Configuration)
            || target.DecisionRevision < 0
            || target.TargetRevision < 0)
        {
            throw new ArgumentException(
                "The recovery target requires identity, decision, configuration and valid revisions.",
                nameof(target));
        }
    }
}
