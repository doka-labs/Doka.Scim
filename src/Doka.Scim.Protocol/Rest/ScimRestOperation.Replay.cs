namespace Doka.Scim.Protocol.Rest;

internal static partial class ScimRestOperation
{
    /// <summary>Requires the grant of a creation and gets the inventory its idempotency key belongs to.</summary>
    private static async Task<ScimProvisioningScope> CreationScopeAsync(
        ScimRestRequest request,
        CancellationToken cancellationToken
    )
    {
        var access = await AuthorizeAsync(request, ScimHttpMethods.Post, null, cancellationToken)
            .ConfigureAwait(false);

        return access.Scope;
    }

    /// <summary>Gets the inventory that the idempotency key of a write on an addressed record belongs to.</summary>
    /// <remarks>
    ///     WHY: A write of an existing record is authorized for its id, which is unknown before the key resolves and
    ///     gone after a DELETE. The search grant, which every key resolution needs, names the same inventory.
    /// </remarks>
    private static async Task<ScimProvisioningScope> AddressedScopeAsync(
        ScimRestRequest request,
        CancellationToken cancellationToken
    )
    {
        var context = request.Context(ScimHttpMethods.Get);
        var access = await ScimChannelAccessResolver
            .For(context.Services, context.ChannelId, ScimChannelKind.Rest)
            .ResolveAsync(
                context.Caller,
                request.Resource.Type,
                ScimProvisioningOperation.Search,
                null,
                cancellationToken)
            .ConfigureAwait(false);

        return access?.Scope ?? throw Missing();
    }

    /// <summary>
    ///     Answers the retry of a successful write with the recorded status and the current representation, or
    ///     without a body when the record no longer exists or the caller may no longer read it.
    /// </summary>
    /// <remarks>
    ///     WHY: The recorded status stays true after a later change, so a retry never learns that its write failed.
    ///     The representation is read again because the receipt holds none.
    /// </remarks>
    internal static async Task<ScimRestOutcome> ReplayAsync(
        ScimRestRequest request,
        ScimIdempotencyReceipt receipt,
        CancellationToken cancellationToken
    )
    {
        var created = receipt.Status == ScimHttpStatusCodes.Created;
        await AuthorizeAsync(
                request,
                created
                    ? ScimHttpMethods.Post
                    : request.Method,
                created
                    ? null
                    : receipt.ResourceId,
                cancellationToken)
            .ConfigureAwait(false);

        var recorded = new ScimRestOutcome { Status = receipt.Status };
        if (receipt.Status == ScimHttpStatusCodes.NoContent)
        {
            return recorded;
        }

        ScimRestOutcome current;
        try
        {
            var id = receipt.ResourceId
                ?? await ResolveAsync(request, request.Resource, request.Key, cancellationToken)
                    .ConfigureAwait(false);

            if (id is null)
            {
                return recorded;
            }

            var outcome = await RunAsync(
                    request,
                    request.Resource.Type,
                    ScimHttpMethods.Get,
                    id,
                    null,
                    cancellationToken)
                .ConfigureAwait(false);

            // WHY: The record may have received another key since; the representation names its current one.
            var key = request.Resource.Key.Read(ScimChannelDocument.Read(outcome), request.Resource.Type);
            current = await AnswerAsync(request, receipt.Status, outcome, cancellationToken, key)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error) when (error.Status is ScimHttpStatusCodes.NotFound
            or ScimHttpStatusCodes.Forbidden)
        {
            return recorded;
        }

        return request.Method == ScimHttpMethods.Put
            ? WithoutValidators(current)
            : current;
    }
}
