namespace Doka.Scim.Protocol.Admission;

internal sealed partial class ScimBulkAdmission : IScimBulkExecution, IScimBulkCycleExecution
{
    private const string OutcomeAdvice =
        "Its outcome may be unknown: read the resource before repeating the operation.";

    private readonly ScimBulkBinding _binding;
    private readonly CancellationToken _callerCancellationToken;
    private readonly IScimAdmissionCoordinator _capacity;
    private readonly ScimOperationContext _context;
    private readonly ScimBulkOptions _options;
    private readonly bool _reserved;
    private readonly Func<bool> _responseStarted;

    public ScimBulkAdmission(
        ScimOperationContext context,
        ScimBulkBinding binding,
        ScimBulkOptions options,
        IScimAdmissionCoordinator capacity,
        bool reserved,
        (Func<bool> ResponseStarted, CancellationToken CallerCancellationToken) caller
    )
    {
        _context = context;
        _binding = binding;
        _options = options;
        _capacity = capacity;
        _reserved = reserved;
        (_responseStarted, _callerCancellationToken) = caller;
    }

    public Task<IReadOnlyList<ScimBulkOutcome>> ExecuteCycleAsync(
        IReadOnlyList<ScimBulkCycleCommand> commands,
        CancellationToken cancellationToken
    ) => ReportFailureAsync(ScimBulkOperation.DispatchCycleAsync(_context, commands, cancellationToken));

    // WHY: IScimBulkExecution.EnterAsync prescribes ValueTask.
    public async ValueTask<IAsyncDisposable?> EnterAsync(
        CancellationToken cancellationToken
    ) => _reserved
        ? null
        : await ScimAdmissionGuard
            .EnterAsync(_context.Services, _capacity, ScimAdmissionUse.Request, cancellationToken)
            .ConfigureAwait(false);

    // WHY: The check calls the access resolver of the host, so a stalled resolver is bounded like the operation it
    // gates.
    public async Task EnsureAccessAsync(
        ScimBulkCommand command,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await ScimOperationBudget
                .ReadAsync(
                    _context.Services,
                    budgetCancellationToken => ScimBulkOperation.EnsureAccessAsync(
                        _context,
                        command,
                        budgetCancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (IsUnexpected(error))
        {
            throw Unexpected(error);
        }
    }

    public async Task<ScimBulkPair?> TryExecutePairAsync(
        ScimBulkCommand first,
        ScimBulkCommand second,
        CancellationToken cancellationToken
    )
    {
        if (_reserved
            || _options.ForceSerial
            || _context.Services.GetService<IScimBulkHostIsolation>() is not { } host)
        {
            return null;
        }

        await using var extra = await ScimAdmissionGuard
            .TryEnterAsync(_context.Services, _capacity, ScimAdmissionUse.Request, cancellationToken)
            .ConfigureAwait(false);

        if (extra is null)
        {
            return null;
        }

        await using var a = _context.Services.CreateAsyncScope();
        await using var b = _context.Services.CreateAsyncScope();
        if (_context.Services.GetRequiredService<IScimResourceService>() is not IScimBulkResourceIsolation
                originalWriter
            || a.ServiceProvider.GetRequiredService<IScimResourceService>() is not IScimBulkResourceIsolation writerA
            || b.ServiceProvider.GetRequiredService<IScimResourceService>() is not IScimBulkResourceIsolation writerB)
        {
            return null;
        }

        var caller = _context.Caller.Clone();
        await using var guard = await host
            .TryLockAsync(caller, _binding.TenantId, _binding.SourceId, first, second, cancellationToken)
            .ConfigureAwait(false);

        if (guard is null)
        {
            return null;
        }

        try
        {
            var proving = ScimOperationBudget.ReadAsync(
                _context.Services,
                budgetCancellationToken => originalWriter.CanExecuteScopedPairAsync(
                    _binding.TenantId,
                    _binding.SourceId,
                    first,
                    writerA,
                    second,
                    writerB,
                    budgetCancellationToken),
                cancellationToken);

            if (!await ReportFailureAsync(proving)
                .ConfigureAwait(false))
            {
                return null;
            }
        }
        catch (ScimProtocolException error) when (!error.IsProviderFailure)
        {
            // WHY: Run ordinary dispatch to attribute malformed input to its own authorized operation. A failure of
            // the store or an expired budget says nothing about the pair, so it stays the result of the operation.
            return null;
        }

        var left = DispatchAsync(a.ServiceProvider, caller.Clone(), first, cancellationToken);
        var right = DispatchAsync(b.ServiceProvider, caller.Clone(), second, cancellationToken);
        await Task
            .WhenAll(left, right)
            .ConfigureAwait(false);

        return new ScimBulkPair(await left.ConfigureAwait(false), await right.ConfigureAwait(false));
    }

    internal async Task<ScimBulkOutcome> ExecuteSingleAsync(
        ScimBulkCommand command,
        CancellationToken cancellationToken
    )
    {
        await using var scope = _context.Services.CreateAsyncScope();

        return await ReportFailureAsync(
                ScimBulkOperation.DispatchAsync(
                    _context.Services,
                    _context.Caller,
                    _binding,
                    command,
                    scope.ServiceProvider,
                    cancellationToken))
            .ConfigureAwait(false);
    }

    private async Task<T> ReportFailureAsync<T>(
        Task<T> operation
    )
    {
        try
        {
            return await operation.ConfigureAwait(false);
        }
        catch (Exception error) when (ScimDatabaseFailure.CanReport(
            error,
            _responseStarted(),
            _callerCancellationToken))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.InternalServerError,
                null,
                "The bulk resource operation could not be confirmed. " + OutcomeAdvice);
        }
        catch (Exception error) when (IsUnexpected(error))
        {
            throw Unexpected(error);
        }
    }

    // WHY: Host code reports its own timeout as a cancellation. Only the cancellation of the request itself ends the
    // whole bulk request.
    private bool IsUnexpected(
        Exception error
    ) => error is not ScimProtocolException
        && (error is not OperationCanceledException || !_callerCancellationToken.IsCancellationRequested)
        && !_responseStarted();

    // WHY: RFC 7644 section 3.7.3 requires the response to include the result of every processed operation, so a
    // failure of host code in one operation becomes that operation's own result and the earlier results stay. The
    // detail stays generic because the exception can carry request data.
    // https://www.rfc-editor.org/rfc/rfc7644#section-3.7.3
    private ScimProtocolException Unexpected(
        Exception error
    )
    {
        OperationFailed(
            _context
                .Services
                .GetRequiredService<ILoggerFactory>()
                .CreateLogger<ScimBulkAdmission>(),
            error.GetType()
                .FullName,
            error);

        return new ScimProtocolException(
            ScimHttpStatusCodes.InternalServerError,
            null,
            "The bulk resource operation could not be completed. " + OutcomeAdvice);
    }

    [LoggerMessage(
        EventId = 1602,
        EventName = "ScimBulkOperationFailure",
        Level = LogLevel.Error,
        Message = "A SCIM Bulk operation failed with an unhandled {ExceptionType}.")]
    private static partial void OperationFailed(
        ILogger logger,
        string? exceptionType,
        Exception error
    );

    private async Task<ScimBulkCompletion> DispatchAsync(
        IServiceProvider services,
        ClaimsPrincipal caller,
        ScimBulkCommand command,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return new ScimBulkCompletion(
                await ReportFailureAsync(
                        ScimBulkOperation.DispatchAsync(services, caller, _binding, command, null, cancellationToken))
                    .ConfigureAwait(false));
        }
        catch (ScimProtocolException error)
        {
            return new ScimBulkCompletion(error);
        }
    }
}
