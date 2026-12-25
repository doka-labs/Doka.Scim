namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimAccountRecovery<TContext> : IScimRecoveryArea<TContext>
    where TContext : DbContext
{
    private readonly TContext _context;
    private readonly ScimAccountMapping<TContext>[] _mappings;

    public ScimAccountRecovery(
        TContext context,
        IEnumerable<ScimAccountMapping<TContext>> mappings
    )
    {
        _context = context;

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        _mappings = mappings.ToArray();
    }

    public string Area => "account-projection";

    public async Task<bool> CanManageAsync(
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        CancellationToken cancellationToken
    )
    {
        var mapping = Locate(scope, target);
        if (mapping is null
            || target.Decision is not ("reconcile" or "resume-link"))
        {
            return false;
        }

        try
        {
            if (target.Decision == "reconcile")
            {
                await mapping
                    .Host
                    .AuthorizeAsync(
                        _context,
                        scope,
                        target.Target,
                        "recover-account",
                        null,
                        new ScimAccountIdentity(target.ObjectKey, target.Incarnation),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                await mapping
                    .Host
                    .AuthorizeAsync(
                        _context,
                        scope,
                        target.Target,
                        "resume-link",
                        target.ObjectKey,
                        null,
                        cancellationToken)
                    .ConfigureAwait(false);

                var (link, account) = await PriorAccountAsync(_context, scope, mapping, target, cancellationToken)
                    .ConfigureAwait(false);

                if (link is null
                    || account is null
                    || account.Incarnation != target.Incarnation)
                {
                    return false;
                }

                if (!link.Deleted
                    && !await ScimAccountAdministration<TContext>
                        .SourceUsers(_context, scope)
                        .AnyAsync(row => row.StorageKey == link.SubjectKey, cancellationToken)
                        .ConfigureAwait(false))
                {
                    return false;
                }

                await mapping
                    .Host
                    .AuthorizeAsync(
                        _context,
                        scope,
                        target.Target,
                        "link",
                        target.ObjectKey,
                        new ScimAccountIdentity(account.Account, account.Incarnation),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public Task<ScimResumeAnalysis> InspectAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        CancellationToken cancellationToken
    ) => InspectCurrentAsync(db, scope, target, null, cancellationToken);

    public Task<ScimResumeAnalysis> InspectPendingAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        ScimResumeResult pending,
        CancellationToken cancellationToken
    ) => InspectCurrentAsync(db, scope, target, pending.Evidence, cancellationToken);

    public async Task<ScimResumeResult> ApplyAsync(
        TContext db,
        ScimProvisioningScope scope,
        Guid operationId,
        ScimResumeTarget target,
        ScimResumeAnalysis current,
        ScimResumeResult? pending,
        CancellationToken cancellationToken
    )
    {
        var mapping = Locate(scope, target)
            ?? throw new InvalidOperationException("The selected account projection is unavailable.");

        var delivery = mapping.Host as IScimDeferredAccountEffects<TContext>;
        if (pending is not null
            && delivery is not null)
        {
            return await delivery
                .ReceiptAsync(db, pending, cancellationToken)
                .ConfigureAwait(false);
        }

        ScimAccountIdentity identity;
        long revision;
        long decision;
        var operation = operationId.ToString("D");
        if (!current.PriorEffectsFenced
            || (target.Decision == "reconcile" && current.DecisionRevision >= mapping.Policy.Generation))
        {
            return new ScimResumeResult(
                ScimResumeState.Blocked,
                operationId,
                target.Incarnation,
                current.DecisionRevision,
                current.TargetRevision,
                null,
                "account-fence-or-generation");
        }

        if (target.Decision == "resume-link")
        {
            if (await ResumeLinkAsync(db, scope, mapping, target, operation, cancellationToken)
                    .ConfigureAwait(false) is not { } resumed)
            {
                return new ScimResumeResult(
                    ScimResumeState.Blocked,
                    operationId,
                    target.Incarnation,
                    current.DecisionRevision,
                    current.TargetRevision,
                    null,
                    "prior-link-unavailable");
            }

            (identity, revision, decision) = resumed;
        }
        else
        {
            identity = new ScimAccountIdentity(target.ObjectKey, target.Incarnation);
            revision = await ScimAccountAdministration<TContext>
                .ReconcileInTransactionAsync(
                    db,
                    scope,
                    mapping,
                    identity,
                    current.TargetRevision,
                    operation,
                    cancellationToken)
                .ConfigureAwait(false);

            decision = mapping.Policy.Generation;
        }

        var receipt = RecordReceipt(
            db,
            target,
            mapping,
            identity,
            operation,
            revision,
            delivery is not null);

        return new ScimResumeResult(
            delivery is null
                ? ScimResumeState.Confirmed
                : ScimResumeState.AwaitingProjection,
            operationId,
            identity.Incarnation,
            decision,
            revision,
            Guid.ParseExact(receipt, "N"));
    }

    /// <summary>Attaches the detached prior link to its account again; returns null when that link or account is
    /// no longer available.</summary>
    private static async Task<(ScimAccountIdentity Identity, long Revision, long Decision)?> ResumeLinkAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountMapping<TContext> mapping,
        ScimResumeTarget target,
        string operation,
        CancellationToken cancellationToken
    )
    {
        var (link, account) = await PriorAccountAsync(db, scope, mapping, target, cancellationToken)
            .ConfigureAwait(false);

        if (account is null
            || link is null
            || !link.Detached
            || link.Deleted
            || account.Incarnation != target.Incarnation)
        {
            return null;
        }

        var identity = new ScimAccountIdentity(account.Account, account.Incarnation);
        var user = await db
            .Set<ScimUser>()
            .SingleAsync(row => row.StorageKey == link.SubjectKey, cancellationToken)
            .ConfigureAwait(false);

        var revision = await db
            .Set<ScimResourceRecord>()
            .Where(row => row.StorageKey == link.SubjectKey)
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);

        mapping.UpdateSource(link, user.Active, revision, operation, scope);
        await mapping
            .AttachAsync(
                db,
                scope,
                link,
                identity,
                operation,
                null,
                false,
                cancellationToken)
            .ConfigureAwait(false);

        return (identity, account.Revision, link.Revision);
    }

    /// <summary>Returns the id of the account event or durable message that records this resumption.</summary>
    private static string RecordReceipt(
        TContext db,
        ScimResumeTarget target,
        ScimAccountMapping<TContext> mapping,
        ScimAccountIdentity identity,
        string operation,
        long revision,
        bool durable
    )
    {
        var accountId = mapping.AccountId(identity);
        string receipt;
        if (!durable)
        {
            receipt = db
                .Set<ScimAccountEvent>()
                .Local
                .Single(item
                    => item.OperationId == operation && item.AccountId == accountId && item.TargetRevision == revision)
                .Id;
        }
        else
        {
            var message = db
                .Set<ScimDeliveryMessage>()
                .Local
                .Single(item => item.OperationId == operation
                    && item.AccountProjection
                    && item.Tenant == mapping.Policy.Tenant
                    && item.Target == target.Target
                    && item.ResourceId
                    == ScimIdentityReservation.KeyFor(target.Target, identity.Key, identity.Incarnation)
                    && item.ResourceRevision == revision);

            receipt = message.Id;
            db
                .GetService<ScimCreateSession>()
                .Approve(
                    db.Add(
                        new ScimManagedProjectionReceipt(
                            id: receipt,
                            operation: JsonSerializer.Serialize(message.Operation()))));
        }

        return receipt;
    }

    private async Task<ScimResumeAnalysis> InspectCurrentAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        Guid? ownReceipt,
        CancellationToken cancellationToken
    )
    {
        var mapping = Locate(scope, target)
            ?? throw new InvalidOperationException("The selected account projection is unavailable.");

        if (target.Decision == "resume-link")
        {
            var (link, account) = await PriorAccountAsync(db, scope, mapping, target, cancellationToken)
                .ConfigureAwait(false);

            if (link is null
                || account is null)
            {
                throw new InvalidOperationException("The resumed link has no prior account.");
            }

            var priorIdentity = new ScimAccountIdentity(account.Account, account.Incarnation);
            _ = await mapping
                .Host
                .ReadAsync(db, scope, target.Target, priorIdentity, cancellationToken)
                .ConfigureAwait(false);

            List<string> blockers = [];
            if (link.Deleted
                || !await db
                    .Set<ScimUser>()
                    .AnyAsync(user => user.StorageKey == link.SubjectKey, cancellationToken)
                    .ConfigureAwait(false))
            {
                blockers.Add("source-deleted");
            }
            else if (!link.Detached
                && ownReceipt is null)
            {
                blockers.Add("prior-link-unavailable");
            }

            if (link.Generation != mapping.Policy.Generation
                || account.Generation != mapping.Policy.Generation)
            {
                blockers.Add("mapping-generation");
            }

            var isFenced = mapping.Host is not IScimDeferredAccountEffects<TContext> queue
                || await queue
                    .IsFencedAsync(db, priorIdentity, ownReceipt, cancellationToken)
                    .ConfigureAwait(false);

            return new ScimResumeAnalysis(
                link.Revision,
                account.Revision,
                account.Incarnation,
                mapping.Policy.Generation.ToString(CultureInfo.InvariantCulture),
                ["resume-link", "link"],
                blockers,
                ["account-host"],
                ["restore-existing-link", "recompute-authorized-rights", "recompute-status"],
                isFenced);
        }

        var identity = new ScimAccountIdentity(target.ObjectKey, target.Incarnation);
        var preview = await ScimAccountAdministration<TContext>
            .PreviewInTransactionAsync(db, scope, mapping, identity, cancellationToken)
            .ConfigureAwait(false);

        var deferred = mapping.Host as IScimDeferredAccountEffects<TContext>;
        var fenced = deferred is null
            || await deferred
                .IsFencedAsync(db, identity, ownReceipt, cancellationToken)
                .ConfigureAwait(false);

        var effects = PreviewEffects(preview);

        return new ScimResumeAnalysis(
            preview.PriorGeneration,
            preview.TargetRevision,
            identity.Incarnation,
            preview.ProposedGeneration.ToString(CultureInfo.InvariantCulture),
            ["recover-account"],
            ownReceipt is null && preview.PriorGeneration >= preview.ProposedGeneration
                ? ["account-fence-or-generation"]
                : [],
            [
                deferred is null
                    ? "atomic-account-host"
                    : "durable-account-receiver",
            ],
            effects,
            fenced);
    }

    private static List<string> PreviewEffects(
        ScimAccountTransition preview
    )
    {
        var effects = preview
            .ProfileFields
            .Select(name => "profile:" + name)
            .ToList();

        if (preview.AddedRights.Count > 0)
        {
            effects.Add("grant-provider-rights");
        }

        if (preview.RemovedRights.Count > 0)
        {
            effects.Add("withdraw-provider-rights");
        }

        if (preview.ProposedStatus.HasValue)
        {
            effects.Add(
                preview.ProposedStatus.Value
                    ? "request-active"
                    : "request-inactive");
        }

        return effects;
    }

    private static async Task<(ScimAccountLink? Link, ScimAccountRecord? Account)> PriorAccountAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountMapping<TContext> mapping,
        ScimResumeTarget target,
        CancellationToken cancellationToken
    )
    {
        var link = await mapping
            .FindLinkAsync(db, scope, target.ObjectKey, cancellationToken)
            .ConfigureAwait(false);

        var account = link?.AccountId is { } id
            ? await ScimAccountMapping<TContext>
                .AccountAsync(db, id, cancellationToken)
                .ConfigureAwait(false)
            : null;

        return (link, account);
    }

    private ScimAccountMapping<TContext>? Locate(
        ScimProvisioningScope scope,
        ScimResumeTarget target
    ) => _mappings.SingleOrDefault(mapping
        => target.Area == Area && mapping.Policy.Covers(scope.TenantId) && mapping.Policy.Target == target.Target);
}
