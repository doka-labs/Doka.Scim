namespace Doka.Scim.Protocol.Search;

internal static partial class ScimSearchOperation
{
    /// <summary>
    ///     The inputs that bind a cursor to the caller, the request and the authorization it was issued under.
    /// </summary>
    private sealed class SearchBinding
    {
        private readonly string _baseUri;
        private readonly string _mediaType;
        private readonly ScimSearchOptions _options;
        private readonly string _path;
        private readonly string _policy;
        private readonly ScimSearchRequest _request;
        private readonly ScimProvisioningScope _scope;
        private readonly ScimCursorAuthorizationStamp? _stamp;
        private readonly string _transport;
        private readonly ScimResourceTypeDefinition[] _types;

        internal SearchBinding(
            bool post,
            ScimCursorAuthorizationStamp? stamp,
            string mediaType,
            ScimProvisioningScope scope,
            string baseUri,
            string path,
            ScimSearchOptions options,
            ScimSearchRequest request,
            string policy,
            ScimResourceTypeDefinition[] types
        )
        {
            _stamp = stamp;
            _mediaType = mediaType;
            _scope = scope;
            _baseUri = baseUri;
            _path = path;
            _options = options;
            _request = request;
            _policy = policy;
            _types = types;
            _transport = post
                ? ScimHttpMethods.Post
                : ScimHttpMethods.Get;
        }

        /// <summary>Digests the binding for the given continuation fingerprint.</summary>
        internal string Compute(
            string fingerprint
        ) => Digest(
            new
            {
                Epoch = _stamp?.Actor,
                AudienceEpoch = _stamp?.Audience,
                mediaType = _mediaType,
                _scope.TenantId,
                _scope.SourceId,
                _scope.ActorId,
                baseUri = _baseUri,
                path = _path,
                _options.AllowFilter,
                _options.AllowSort,
                _options.AllowCursor,
                _options.AllowOffset,
                _options.MaximumPageSize,
                _options.DefaultPageSize,
                _request.Method,
                Transport = _transport,
                Fingerprint = fingerprint,
                policy = _policy,
                Types = _types
                    .Select(item => item.Name)
                    .Order(StringComparer.Ordinal),
            });
    }

    /// <summary>
    ///     The page found for the granted types, with what its projection and the confirmation of its release need.
    /// </summary>
    private sealed class SearchRelease : IDisposable
    {
        private readonly string _audience;
        private readonly IScimCursorAuthorization? _authority;
        private readonly Dictionary<string, ScimMemberCarriers> _carriers = new(StringComparer.Ordinal);
        private readonly bool _continuing;
        private readonly IScimDeviceGrantRevision? _deviceGrants;
        private readonly string? _deviceRevision;
        private readonly SearchGrants _grants;
        private readonly string _mediaType;
        private readonly Dictionary<(string Type, string Id), ScimResourceProjection> _objectProjections;
        private readonly GrantedType[] _ordered;
        private readonly ScimIdentityPage _page;
        private readonly Dictionary<string, ScimResourceProjection> _projections;
        private readonly ScimCursorAuthorizationStamp? _stamp;

        internal SearchRelease(
            SearchGrants grants,
            GrantedType[] ordered,
            ScimIdentityPage page,
            Dictionary<string, ScimResourceProjection> projections,
            Dictionary<(string Type, string Id), ScimResourceProjection> objectProjections,
            string mediaType,
            (IScimCursorAuthorization? Authority, ScimCursorAuthorizationStamp? Stamp, string Audience) cursor,
            (IScimDeviceGrantRevision? Grants, string? Revision) device,
            bool continuing
        )
        {
            _grants = grants;
            _ordered = ordered;
            _page = page;
            _projections = projections;
            _objectProjections = objectProjections;
            _mediaType = mediaType;
            (_authority, _stamp, _audience) = cursor;
            (_deviceGrants, _deviceRevision) = device;
            _continuing = continuing;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            foreach (var carriers in _carriers.Values)
            {
                carriers.Dispose();
            }
        }

        /// <summary>Projects the authorized representation of the page row at the given index.</summary>
        internal JsonObject Project(
            int index
        )
        {
            var row = _page.Resources[index];
            if (row.Id is null)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.ServiceUnavailable,
                    null,
                    "The search row is missing its resource identity.");
            }

            var snapshot = (_page.Snapshots
                ?? throw new InvalidOperationException("A validated page with rows carries their snapshots."))[index];

            if (!_grants.Granted.TryGetValue(row.ResourceType, out var item)
                || item.Grant.AllowedIds?.Contains(row.Id) == false
                || snapshot.Revision != row.Revision)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.InternalServerError,
                    null,
                    "The search row does not match the authorized representation.");
            }

            return ScimProvisioningSelection.Project(
                    snapshot,
                    item.Type,
                    item.Access,
                    _objectProjections.GetValueOrDefault((row.ResourceType, row.Id)) ?? _projections[row.ResourceType],
                    _mediaType,
                    row.Id,
                    ScimMemberView.Response(_carriers.GetValueOrDefault(row.ResourceType)))
                .Document;
        }

        /// <summary>Reads the recorded carriers of the page rows whose type a mirroring agreement covers.</summary>
        internal async Task ReadCarriersAsync(
            IScimMemberCarrierStore? store,
            CancellationToken cancellationToken
        )
        {
            foreach (var group in _page
                .Resources
                .GroupBy(row => row.ResourceType, StringComparer.Ordinal)
                .ToArray())
            {
                if (_grants.Granted.TryGetValue(group.Key, out var item)
                    && await ScimMemberAgreement
                        .CarriersAsync(
                            store,
                            item.Access,
                            item.Type,
                            group
                                .Select(row => row.Id)
                                .ToArray(),
                            cancellationToken)
                        .ConfigureAwait(false) is { } carriers)
                {
                    _carriers[group.Key] = carriers;
                }
            }
        }

        /// <summary>
        ///     Confirms before and after the release that the disclosure, every grant, the cursor authorization and
        ///     the device grant revision are still those the page was searched under.
        /// </summary>
        internal async Task VerifyAsync(
            CancellationToken cancellationToken
        )
        {
            foreach (var entry in _ordered)
            {
                entry.Access.VerifyDisclosure(entry.Type);
            }

            var scope = _grants.Scope;
            if (!await _grants
                    .ReauthorizeAsync(cancellationToken)
                    .ConfigureAwait(false)
                || (_authority is not null
                    && !await _authority
                        .IsCurrentAsync(
                            scope,
                            _audience,
                            _stamp ?? throw new InvalidOperationException("The cursor authority observed no stamp."),
                            cancellationToken)
                        .ConfigureAwait(false))
                || (_deviceGrants is not null
                    && _deviceRevision
                    != await _deviceGrants
                        .GetAsync(scope, cancellationToken)
                        .ConfigureAwait(false)))
            {
                throw _continuing
                    ? new ScimProtocolException(
                        ScimHttpStatusCodes.BadRequest,
                        ScimErrorKeywords.InvalidCursor,
                        "The continuation is invalid.")
                    : new ScimProtocolException(
                        ScimHttpStatusCodes.ServiceUnavailable,
                        null,
                        "The authorization changed during the search.");
            }
        }
    }
}
