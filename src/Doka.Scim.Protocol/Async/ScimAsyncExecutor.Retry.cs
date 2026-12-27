namespace Doka.Scim.Protocol.Async;

internal sealed partial class ScimAsyncExecutor
{
    /// <summary>Tells whether the error ends the operation, so that no further attempt follows.</summary>
    private bool Ends(
        ScimProtocolException error,
        DateTimeOffset accepted
    ) => IsFinal(error) || IsExpired(accepted);

    // WHY: A 5xx describes the provider and not the request, so a later attempt can succeed; only 501 names a missing
    // capability that another attempt does not add.
    // https://www.rfc-editor.org/rfc/rfc9110#section-15.6
    private static bool IsFinal(
        ScimProtocolException error
    ) => error.Status is < ScimHttpStatusCodes.InternalServerError or ScimHttpStatusCodes.NotImplemented;

    private bool IsExpired(
        DateTimeOffset accepted
    ) => _clock.GetUtcNow() - accepted >= _options.RetryLifetime;

    /// <summary>
    ///     Records the failure of the last attempt as the result once the operation is older than its retry lifetime.
    /// </summary>
    /// <remarks>
    ///     WHY: RFC 9967 section 2.5.1.2 requires a completion event for each operation, so repeated attempts must
    ///     end. The failed attempt may have left its scope unusable or used up its budget; the result gets its own.
    ///     https://www.rfc-editor.org/rfc/rfc9967#section-2.5.1.2
    /// </remarks>
    private async Task EndExpiredAsync(
        ScimAsyncRecord record,
        Exception error,
        CancellationToken cancellationToken
    )
    {
        if (!IsExpired(record.Accepted))
        {
            return;
        }

        var failure = error as ScimProtocolException
            ?? new ScimProtocolException(
                ScimHttpStatusCodes.InternalServerError,
                null,
                "The resource operation could not be confirmed.");

        try
        {
            await using var work = _factory.CreateAsyncScope();
            await ScimOperationBudget
                .WriteAsync(
                    work.ServiceProvider,
                    async budgetCancellationToken =>
                    {
                        await RejectAsync(work.ServiceProvider, record, failure, budgetCancellationToken)
                            .ConfigureAwait(false);

                        return true;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch when (!cancellationToken.IsCancellationRequested)
        {
            // WHY: The operation is still pending, so its next attempt tries again to record a result. The exception
            // stays out of the log because host and store exceptions can carry protected request data.
            OperationFailure(_logger);
        }
    }

    private async Task RejectAsync(
        IServiceProvider services,
        ScimAsyncRecord record,
        ScimProtocolException error,
        CancellationToken cancellationToken
    )
    {
        var data = ReadRequest(services, record.Intent);
        try
        {
            if (await RestoreAsync(services, record, data, null, cancellationToken)
                    .ConfigureAwait(false) is { } execution)
            {
                await execution
                    .RejectAsync(error, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(data.Body);
        }
    }
}
