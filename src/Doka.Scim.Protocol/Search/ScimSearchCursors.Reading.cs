namespace Doka.Scim.Protocol.Search;

public sealed partial class ScimSearchCursors
{
    /// <summary>
    ///     Verifies issuer, scope, query, policy and original expiry before returning an internal seek boundary.
    /// </summary>
    public async Task<(ScimSearchPosition Position, bool Backward)> ReadAsync(
        ScimProvisioningScope scope,
        string binding,
        string revision,
        string token,
        Func<string, bool>? allowPriorRevision,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(revision);
        ArgumentNullException.ThrowIfNull(token);

        var (position, backward, _) = await ReadAsync(
                scope,
                binding,
                revision,
                token,
                allowPriorRevision,
                null,
                cancellationToken)
            .ConfigureAwait(false);

        return (position ?? throw Unavailable(), backward);
    }

    /// <summary>
    ///     Reads the position of a cursor and the 1-based index of its boundary row; null is the start position of
    ///     a count-only page.
    /// </summary>
    internal async Task<(ScimSearchPosition? Position, bool Backward, int Index)> ReadAsync(
        ScimProvisioningScope scope,
        string binding,
        string revision,
        string token,
        Func<string, bool>? allowPriorRevision,
        ScimSearchRequest? request,
        CancellationToken cancellationToken
    )
    {
        var state = await UnprotectAsync(Decode(token), scope, false, cancellationToken)
            .ConfigureAwait(false);

        if (state.Binding != Context(scope, binding)
            || (request is not null && state.CountBinding is null))
        {
            throw Invalid();
        }

        if (state.Reference is { } key)
        {
            var sameRevision = state.Revision == RevisionKey(revision);
            CheckReferenceExpiry(state, sameRevision, allowPriorRevision, request);
            var stored = await _store
                .ReadAsync(scope, key, cancellationToken)
                .ConfigureAwait(false);

            if (stored is null)
            {
                if (state.Expires > _clock.GetUtcNow())
                {
                    throw Unavailable();
                }

                throw sameRevision && CountMatches(state, request)
                    ? Expired()
                    : Invalid();
            }

            var referenced = await UnprotectAsync(stored, scope, true, cancellationToken)
                .ConfigureAwait(false);

            if (referenced.Reference is not null
                || referenced with
                {
                    Reference = key,
                    Position = null,
                    Revision = RevisionKey(referenced.Revision),
                }
                != state)
            {
                throw Unavailable();
            }

            state = referenced;
        }

        CheckCurrent(state, revision, allowPriorRevision, request);

        return (state.Position, state.Backward, state.Index);
    }

    /// <summary>Decodes the wire form of a cursor, rejecting every encoding that would not round-trip.</summary>
    private static byte[] Decode(
        string token
    )
    {
        if (!HasIssuerFormat(token))
        {
            throw Invalid();
        }

        token = token[WirePrefix.Length..];
        if (token.Length == 0
            || !token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            throw Invalid();
        }

        byte[] bytes;
        try
        {
            bytes = Base64Url.DecodeFromChars(token);
        }
        catch (FormatException)
        {
            throw Invalid();
        }

        if (Base64Url.EncodeToString(bytes) != token)
        {
            throw Invalid();
        }

        return bytes;
    }

    private void CheckReferenceExpiry(
        Envelope state,
        bool sameRevision,
        Func<string, bool>? allowPriorRevision,
        ScimSearchRequest? request
    )
    {
        if (state.Expires > _clock.GetUtcNow())
        {
            return;
        }

        if (!CountMatches(state, request))
        {
            throw Invalid();
        }

        if (sameRevision)
        {
            throw Expired();
        }

        if (allowPriorRevision is null)
        {
            throw Invalid();
        }

        // WHY: The reference contains a digest. The grant check needs the authenticated original revision.
    }

    /// <summary>
    ///     Requires the authenticated revision, the original expiry and the count binding of the cursor to hold for
    ///     this request.
    /// </summary>
    private void CheckCurrent(
        Envelope state,
        string revision,
        Func<string, bool>? allowPriorRevision,
        ScimSearchRequest? request
    )
    {
        if (state.Revision != revision
            && allowPriorRevision?.Invoke(state.Revision) != true)
        {
            throw Invalid();
        }

        if (state.Expires <= _clock.GetUtcNow())
        {
            throw CountMatches(state, request)
                ? Expired()
                : Invalid();
        }

        if (request is null)
        {
            return;
        }

        if (state.CountBinding is not "absent"
            && request.CountBinding != "absent"
            && state.CountFromBody != request.CountFromBody)
        {
            throw Invalid();
        }

        if (request.InvalidCount
            || state.CountBinding != request.CountBinding)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidCount,
                "The requested cursor count is invalid.");
        }
    }

    private static bool CountMatches(
        Envelope state,
        ScimSearchRequest? request
    ) => request is null
        || (!request.InvalidCount
            && state.CountBinding == request.CountBinding
            && state.CountFromBody == request.CountFromBody);

    internal static bool HasIssuerFormat(
        string token
    ) => token.StartsWith(WirePrefix, StringComparison.Ordinal);
}
