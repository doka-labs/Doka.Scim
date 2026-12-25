namespace Doka.Scim.Protocol.Search;

internal static partial class ScimSearchOperation
{
    /// <summary>
    ///     Searches the admitted request under the current grant revisions and releases the authorized page with its
    ///     cursors.
    /// </summary>
    private static async Task<ScimSearchOperationOutcome> SearchAsync(
        ScimOperationContext context,
        ScimSearchOperationRequest operation,
        SearchGrants grants,
        SearchQuery query,
        GrantedType[] ordered,
        ScimOperationBudget budget
    )
    {
        var cancellationToken = budget.Token;
        var request = query.Request;
        var scope = grants.Scope;
        var primary = grants.Primary;
        var path = operation.Path;
        var types = operation.Types;
        var (deviceGrants, deviceRevision) = await DeviceRevisionAsync(context, scope, ordered, cancellationToken)
            .ConfigureAwait(false);

        var mediaType = operation.MediaType;
        var currentGrants = Revisions(ordered, deviceRevision);

        var revision = JsonSerializer.Serialize(currentGrants);
        var baseUri = primary.Access.ServiceBase.AbsoluteUri;
        var audience = Audience(baseUri, path, types);

        var (authority, stamp) = await ObserveCursorAuthorizationAsync(
                context,
                request,
                scope,
                (audience, revision),
                prior => CanContinue(ordered, prior, currentGrants),
                cancellationToken)
            .ConfigureAwait(false);

        var binding = new SearchBinding(
            operation.IsPost,
            stamp,
            mediaType,
            scope,
            baseUri,
            path,
            query.Options,
            request,
            query.Policy,
            types).Compute(request.ContinuationFingerprint);

        var (position, backward, index) = await ReadPositionAsync(
                () => CreateCursors(context, operation),
                request,
                scope,
                (binding, revision),
                old => CanContinue(ordered, old, currentGrants),
                cancellationToken)
            .ConfigureAwait(false);

        var (requests, projections, objectProjections) = BuildRequests(
            ordered,
            primary,
            request,
            query.Options,
            mediaType,
            position,
            backward);

        var cursor = request.Method == ScimPaginationMethod.Cursor;
        var found = await FindPageAsync(context, path, primary, requests, cancellationToken)
            .ConfigureAwait(false);

        var page = cursor && position is null
            ? WithExactTotal(found, requests[0].Count)
            : found;

        CheckPage(page, requests[0], query.Options, cursor, position is not null, primary);
        using var release = new SearchRelease(
            grants,
            ordered,
            page,
            projections,
            objectProjections,
            mediaType,
            (authority, stamp, audience),
            (deviceGrants, deviceRevision),
            position is not null);

        await release
            .ReadCarriersAsync(context.Services.GetService<IScimMemberCarrierStore>(), cancellationToken)
            .ConfigureAwait(false);

        return await ReleasePageAsync(
                context,
                operation,
                request,
                page,
                (position, backward, index),
                release.Project,
                query.Options,
                ordered.Any(item => item.Grant.ReferenceOnly),
                scope,
                binding,
                revision,
                query.TokenBudget,
                () => CreateCursors(context, operation),
                budget,
                release.VerifyAsync)
            .ConfigureAwait(false);
    }

    /// <summary>Digests the service base, path and resource types that a cursor authorization is scoped to.</summary>
    private static string Audience(
        string baseUri,
        string path,
        ScimResourceTypeDefinition[] types
    ) => Digest(
        new
        {
            baseUri,
            path,
            Types = types
                .Select(item => item.Name)
                .Order(StringComparer.Ordinal),
        });

    /// <summary>Reads the device grant revision when the search includes devices or endpoint applications.</summary>
    private static async Task<(IScimDeviceGrantRevision? Grants, string? Revision)> DeviceRevisionAsync(
        ScimOperationContext context,
        ScimProvisioningScope scope,
        GrantedType[] ordered,
        CancellationToken cancellationToken
    )
    {
        var deviceGrants = ordered.Any(item
            => item.Type.BaseSchema.Id == ScimDeviceSchemas.Device.Id
            || item.Type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id)
            ? context.Services.GetRequiredService<IScimDeviceGrantRevision>()
            : null;

        var deviceRevision = deviceGrants is null
            ? null
            : await deviceGrants
                .GetAsync(scope, cancellationToken)
                .ConfigureAwait(false);

        return (deviceGrants, deviceRevision);
    }

    /// <summary>
    ///     Observes the cursor authorization of the caller for a cursor search that issues or reads a cursor.
    /// </summary>
    private static async Task<(IScimCursorAuthorization? Authority, ScimCursorAuthorizationStamp? Stamp)>
        ObserveCursorAuthorizationAsync(
            ScimOperationContext context,
            ScimSearchRequest request,
            ScimProvisioningScope scope,
            (string Audience, string Revision) target,
            Func<string, bool> canContinue,
            CancellationToken cancellationToken
        )
    {
        var authority = request.Method == ScimPaginationMethod.Cursor
            ? context.Services.GetRequiredService<IScimCursorAuthorization>()
            : null;

        var stamp = authority is null
            ? null
            : await authority
                .ObserveAsync(scope, target.Audience, target.Revision, canContinue, cancellationToken)
                .ConfigureAwait(false);

        return (authority, stamp);
    }

    /// <summary>
    ///     Rejects a continuation that an index search cannot use, and reads the position of a cursor search.
    /// </summary>
    private static async Task<(ScimSearchPosition? Position, bool Backward, int Index)> ReadPositionAsync(
        Func<ScimSearchCursors> cursors,
        ScimSearchRequest request,
        ScimProvisioningScope scope,
        (string Binding, string Revision) bound,
        Func<string, bool> canContinue,
        CancellationToken cancellationToken
    )
    {
        var cursor = request.Method == ScimPaginationMethod.Cursor;
        if (!cursor
            && request.Cursor is { Length: > 0 } extra
            && ScimSearchCursors.HasIssuerFormat(extra))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidCursor,
                "The continuation is invalid.");
        }

        if (!cursor
            || string.IsNullOrEmpty(request.Cursor))
        {
            return (null, false, 0);
        }

        return await cursors()
            .ReadAsync(
                scope,
                bound.Binding,
                bound.Revision,
                request.Cursor,
                canContinue,
                request,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Searches one collection, or every granted type for a root search.</summary>
    private static async Task<ScimIdentityPage> FindPageAsync(
        ScimOperationContext context,
        string path,
        GrantedType primary,
        List<ScimIdentitySearchRequest> requests,
        CancellationToken cancellationToken
    ) => path.Length != 0
        ? await (primary.Grant.Consistency ?? context.Services.GetRequiredService<IScimIdentitySearch>())
            .SearchAsync(requests[0], cancellationToken)
            .ConfigureAwait(false)
        : await (primary.Grant.Consistency ?? context.Services.GetRequiredService<IScimMultiResourceSearch>())
            .SearchAsync(requests, cancellationToken)
            .ConfigureAwait(false);
}
