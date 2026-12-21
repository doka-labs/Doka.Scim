namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimCreateTransactionInterceptor : DbTransactionInterceptor
{
    public override InterceptionResult TransactionCommitting(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result
    ) => Validate(eventData, result);

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default
    ) => ValueTask.FromResult(Validate(eventData, result));

    public override InterceptionResult TransactionRollingBack(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result
    ) => Validate(eventData, result);

    public override ValueTask<InterceptionResult> TransactionRollingBackAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default
    ) => ValueTask.FromResult(Validate(eventData, result));

    private static InterceptionResult Validate(
        TransactionEventData eventData,
        InterceptionResult result
    )
    {
        eventData
            .Context
            ?.GetService<ScimCreateSession>()
            .ValidateTransactionEnd(eventData.TransactionId);

        return result;
    }
}
