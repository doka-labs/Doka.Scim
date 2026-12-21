namespace Doka.EntityFrameworkCore.Scim;

// WHY: Implementations are registered and resolved per closed context type; no consumer needs a variant
// conversion.
// ReSharper disable once TypeParameterCanBeVariant
internal interface IScimDeferredAccountEffects<TStore>
    where TStore : DbContext
{
    Task<bool> IsFencedAsync(
        TStore db,
        ScimAccountIdentity identity,
        Guid? ownReceipt,
        CancellationToken cancellationToken
    );

    Task<ScimResumeResult> ReceiptAsync(
        TStore db,
        ScimResumeResult pending,
        CancellationToken cancellationToken
    );

    Task EnqueueAsync(
        TStore db,
        ScimAccountProjection projection,
        CancellationToken cancellationToken
    );
}
