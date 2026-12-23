namespace Doka.Scim.Protocol.Rest;

internal static partial class ScimRestOperation
{
    private static readonly string[] s_recordMethods =
    [
        ScimHttpMethods.Get,
        ScimHttpMethods.Head,
        ScimHttpMethods.Put,
        ScimHttpMethods.Patch,
        ScimHttpMethods.Delete,
    ];

    /// <summary>Answers OPTIONS with the methods the caller may apply to the addressed record.</summary>
    /// <remarks>
    ///     An existing record lists every method whose grant the caller holds on it; a key of no record lists PUT
    ///     and POST when the caller may create. PATCH never creates, so only an existing record can list it.
    /// </remarks>
    private static async Task<ScimRestOutcome> OptionsAsync(
        ScimRestRequest request,
        CancellationToken cancellationToken
    ) => new()
    {
        Status = ScimHttpStatusCodes.NoContent,
        Allow = await AllowedAsync(request, cancellationToken)
            .ConfigureAwait(false),
    };

    /// <summary>
    ///     Answers a recognized method the record does not allow with 405 and the methods the caller may apply.
    /// </summary>
    /// <remarks>https://www.rfc-editor.org/rfc/rfc9110#section-15.5.6</remarks>
    private static async Task<ScimRestOutcome> NotAllowedAsync(
        ScimRestRequest request,
        CancellationToken cancellationToken
    ) => ScimRestProblem.Create(ScimHttpStatusCodes.MethodNotAllowed, "Method not allowed.") with
    {
        Allow = await AllowedAsync(request, cancellationToken)
            .ConfigureAwait(false),
    };

    /// <summary>Lists the methods the caller may apply to the addressed record, OPTIONS included.</summary>
    /// <remarks>The key resolves through the same search as every method, so the list discloses no more.</remarks>
    private static async Task<ImmutableArray<string>> AllowedAsync(
        ScimRestRequest request,
        CancellationToken cancellationToken
    )
    {
        var id = await ResolveAsync(request, request.Resource, request.Key, cancellationToken)
            .ConfigureAwait(false);

        var allowed = ImmutableArray.CreateBuilder<string>();
        if (id is null)
        {
            if (await MayAsync(request, ScimHttpMethods.Post, null, cancellationToken)
                .ConfigureAwait(false))
            {
                allowed.Add(ScimHttpMethods.Put);
                allowed.Add(ScimHttpMethods.Post);
            }
        }
        else
        {
            foreach (var method in s_recordMethods)
            {
                if (await MayAsync(request, method, id, cancellationToken)
                    .ConfigureAwait(false))
                {
                    allowed.Add(method);
                }
            }
        }

        allowed.Add(ScimHttpMethods.Options);

        return allowed.ToImmutable();
    }

    private static async Task<bool> MayAsync(
        ScimRestRequest request,
        string method,
        string? id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await AuthorizeAsync(request, method, id, cancellationToken)
                .ConfigureAwait(false);

            return true;
        }
        catch (ScimProtocolException error) when (error.Status is ScimHttpStatusCodes.NotFound
            or ScimHttpStatusCodes.Forbidden)
        {
            return false;
        }
    }
}
