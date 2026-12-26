namespace Doka.Scim.Protocol.Async;

/// <summary>
///     Executes durably accepted asynchronous work: one pass picks up pending operations under the worker budget,
///     executes each under the restored authorization of its original caller and records its terminal result.
/// </summary>
/// <remarks>
///     WHY: The scan position and the open claims carry over between passes, so the host keeps one instance for the
///     lifetime of its worker and runs the passes one at a time.
/// </remarks>
internal sealed partial class ScimAsyncExecutor
{
    private readonly List<(ScimAsyncIntent Intent, DateTimeOffset Claimed)> _claims = [];
    private readonly TimeProvider _clock;
    private readonly IServiceScopeFactory _factory;
    private readonly ScimAsyncExecutionHost _host;
    private readonly ILogger _logger;
    private readonly ScimAsyncOptions _options;
    private ScimAsyncPosition? _passEnd;
    private ScimAsyncPosition? _position;

    /// <summary>Creates the executor of one host's worker.</summary>
    /// <param name="factory">Creates the scope of each scan and of each operation.</param>
    /// <param name="clock">The clock of expiries, signatures and retention.</param>
    /// <param name="options">The asynchronous options of the host.</param>
    /// <param name="host">What the executor needs from the host that runs it.</param>
    /// <param name="logger">The logger of the host's worker.</param>
    internal ScimAsyncExecutor(
        IServiceScopeFactory factory,
        TimeProvider clock,
        ScimAsyncOptions options,
        ScimAsyncExecutionHost host,
        ILogger logger
    )
    {
        _factory = factory;
        _clock = clock;
        _options = options;
        _host = host;
        _logger = logger;
    }

    /// <summary>
    ///     Runs one pass: purges expired sensitive input, executes up to 32 pending operations in acceptance order and
    ///     purges results and evidence past their lifetime.
    /// </summary>
    internal async Task RunPassAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: The access audit observed the request that the provider accepted. The journal records what its later
        // execution changed.
        ScimAccessTrail.MarkObserved();
        await using var scan = _factory.CreateAsyncScope();
        var store = scan.ServiceProvider.GetRequiredService<IScimAsyncStore>();
        await store
            .PurgeSensitiveAsync(32, cancellationToken)
            .ConfigureAwait(false);

        var admission = _host.Admission(scan.ServiceProvider);
        for (var attempted = 0; attempted < 32; attempted++)
        {
            // WHY: The end of the pending keys names no request data, so it is read before the permit. A scan that
            // finds nothing then occupies no capacity and never shows as active work.
            _passEnd ??= await ScimOperationBudget
                .ReadAsync(scan.ServiceProvider, store.FindPendingEndAsync, cancellationToken)
                .ConfigureAwait(false);

            if (_passEnd is null)
            {
                break;
            }

            await using var permit = await admission
                .TryEnterAsync(ScimAdmissionUse.Worker, cancellationToken)
                .ConfigureAwait(false);

            if (permit is null)
            {
                break;
            }

            var pending = await ScimOperationBudget
                .ReadAsync(
                    scan.ServiceProvider,
                    budgetCancellationToken => store.ReadPendingWindowAsync(
                        1,
                        _position,
                        _passEnd,
                        budgetCancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);

            if (pending.Count == 0)
            {
                _position = null;
                _passEnd = null;
                break;
            }

            var record = pending[0];
            _position = new ScimAsyncPosition(record.Accepted, record.Intent.TransactionId);
            try
            {
                await using var work = _factory.CreateAsyncScope();
                await ScimOperationBudget
                    .WriteAsync(
                        work.ServiceProvider,
                        async budgetCancellationToken =>
                        {
                            await ProcessAsync(work.ServiceProvider, record, budgetCancellationToken)
                                .ConfigureAwait(false);

                            return true;
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested)
            {
                // WHY: A failed or uncertain commit remains recoverable from the durable operation, so the scan goes on
                // with the next one. The exception stays out of the log because host and store exceptions can carry
                // protected request data.
                OperationFailure(_logger);
                await EndExpiredAsync(record, error, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                await ReleaseClaimsAsync(store, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        await store
            .PurgeAsync(_clock.GetUtcNow() - _options.ResultLifetime, 32, cancellationToken)
            .ConfigureAwait(false);

        await store
            .PurgeEvidenceAsync(_clock.GetUtcNow() - _options.HistoryLifetime, 32, cancellationToken)
            .ConfigureAwait(false);
    }

    // WHY: The claim is recorded where the execution is certain to start, after the caller and its access were
    // restored. An operation that cannot be executed in this scan therefore costs no write and keeps reading as
    // waiting.
    /// <summary>Marks the operation as executing, unless another attempt completed it meanwhile.</summary>
    private async Task<bool> ClaimAsync(
        IScimAsyncStore store,
        ScimAsyncIntent intent,
        CancellationToken cancellationToken
    )
    {
        if (await store
                .ClaimAsync(intent, cancellationToken)
                .ConfigureAwait(false) is not { } claimed)
        {
            return false;
        }

        _claims.Add((intent, claimed));

        return true;
    }

    // WHY: The terminal state replaces the claim with the start of its execution in the same commit, so a settled
    // operation needs no statement of its own to stop reading as active.
    private void Settle(
        ScimAsyncIntent intent
    ) => _claims.RemoveAll(claim => claim.Intent.TransactionId == intent.TransactionId);

    // WHY: An attempt that ends without a terminal state leaves the operation waiting for the next scan. Withdrawing
    // the claim keeps such an operation from reading as active. A worker that stops before this point leaves the
    // claim behind, which then ages into a stale one; the next scan picks the operation up either way.
    private async Task ReleaseClaimsAsync(
        IScimAsyncStore store,
        CancellationToken cancellationToken
    )
    {
        if (_claims.Count == 0)
        {
            return;
        }

        try
        {
            // WHY: The indexable collection is walked by index; the body leaves it unchanged.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var i = 0; i < _claims.Count; i++)
            {
                var (intent, claimed) = _claims[i];
                await store
                    .ReleaseClaimAsync(intent, claimed, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch when (!cancellationToken.IsCancellationRequested)
        {
            // WHY: A claim that cannot be withdrawn ages into a stale one, and the next scan picks the operation up
            // either way. The exception stays out of the log because store exceptions can carry protected request data.
            OperationFailure(_logger);
        }
        finally
        {
            _claims.Clear();
        }
    }

    private async Task ProcessOneAsync(
        IServiceProvider services,
        ScimAsyncRecord record,
        ScimAsyncData data,
        CyclePart? cycle,
        CancellationToken cancellationToken
    )
    {
        using var activity = _host.StartExecution(record.Intent.TraceParent);
        var execution = await RestoreAsync(services, record, data, cycle, cancellationToken)
            .ConfigureAwait(false);

        if (execution is null)
        {
            return;
        }

        try
        {
            await ExecuteAsync(services, execution, record.Intent, data, cycle, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error) when (Ends(error, record.Accepted))
        {
            if (cycle is null)
            {
                await execution
                    .RejectAsync(error, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                cycle.Error = error;
                cycle.Reject = execution.RejectAsync;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(execution.Data.Body);
        }
    }

    /// <summary>
    ///     Restores the original caller and the grant of the stored operation, or the host's confirmed denial, and
    ///     binds them to the operation. Returns null when the grant does not bind, which leaves the operation alone.
    /// </summary>
    private async Task<Execution?> RestoreAsync(
        IServiceProvider services,
        ScimAsyncRecord record,
        ScimAsyncData data,
        CyclePart? cycle,
        CancellationToken cancellationToken
    )
    {
        var intent = record.Intent;
        var store = services.GetRequiredService<IScimAsyncStore>();
        var authority = services.GetRequiredService<IScimAsyncAuthority>();
        var caller = await authority
            .RestoreAsync(intent.Scope, cancellationToken)
            .ConfigureAwait(false);

        var id = Execution.OperationId(intent);
        var grant = caller is null
            ? null
            : await authority
                .ResolveAsync(caller, intent.ResourceType, intent.Method, id, false, cancellationToken)
                .ConfigureAwait(false);

        var denied = grant is null;
        grant ??= await authority
            .ConfirmExecutionDenialAsync(
                intent.Scope,
                intent.ResourceType,
                intent.Method,
                intent.SubjectId,
                intent.TransactionId,
                cancellationToken)
            .ConfigureAwait(false);

        return Execution.TryBind(
            this,
            services,
            record,
            data,
            cycle,
            store,
            authority,
            caller,
            grant,
            denied);
    }

    /// <summary>
    ///     Executes the bound operation under the restored access of the original caller, or hands a mutually
    ///     dependent Bulk creation to its cycle.
    /// </summary>
    private async Task ExecuteAsync(
        IServiceProvider services,
        Execution execution,
        ScimAsyncIntent intent,
        ScimAsyncData data,
        CyclePart? cycle,
        CancellationToken cancellationToken
    )
    {
        if (execution.Denied
            || execution.Caller is not { } caller)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "Authorization for the original operation was revoked.");
        }

        var access = await execution
            .RestoreAccessAsync(caller, execution.Grant, data, cancellationToken)
            .ConfigureAwait(false);

        if (access is null)
        {
            // WHY: The host can restore the original catalog, so the operation waits. RFC 9967 section 2.5.1.2 still
            // requires its completion event, and the grant that signs it is available.
            // https://www.rfc-editor.org/rfc/rfc9967#section-2.5.1.2
            if (!execution.Expired)
            {
                return;
            }

            throw new ScimProtocolException(
                ScimHttpStatusCodes.InternalServerError,
                null,
                "The original provisioning context is unavailable.");
        }

        execution.MarkCatalogChecked();
        if (!await execution
            .CheckEarlierBulkPartsAsync(cycle, cancellationToken)
            .ConfigureAwait(false))
        {
            return;
        }

        if (execution.OpenInput(access) is { } meSubjectKey)
        {
            await ScimMeBinding
                .RequireUnboundCreateAsync(
                    services,
                    caller,
                    access,
                    execution.Grant.ResourceType,
                    meSubjectKey,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (execution.BoundSubject)
        {
            await execution
                .ValidateSubjectAsync(caller, access, cancellationToken)
                .ConfigureAwait(false);
        }

        var write = execution.Prepare(caller, access);
        if (cycle is not null)
        {
            write.JoinCycle(cycle);

            return;
        }

        var store = services.GetRequiredService<IScimAsyncStore>();
        if (!await ClaimAsync(store, intent, cancellationToken)
            .ConfigureAwait(false))
        {
            return;
        }

        await store
            .ExecuteAsync(intent, write.CompleteAsync, write.WriteAsync, cancellationToken)
            .ConfigureAwait(false);

        Settle(intent);
    }

    [LoggerMessage(2, LogLevel.Error, "Asynchronous SCIM execution did not confirm a terminal state.")]
    private static partial void OperationFailure(
        ILogger logger
    );
}
