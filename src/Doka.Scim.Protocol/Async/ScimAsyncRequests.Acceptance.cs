namespace Doka.Scim.Protocol.Async;

internal static partial class ScimAsyncRequests
{
    /// <summary>
    ///     One single-resource request accepted for asynchronous execution: the access it is accepted under, the
    ///     reserved subject and the reading of its completion within the wait budget.
    /// </summary>
    private sealed class Acceptance
    {
        private static readonly string[] s_headers =
        [
            ScimHttpHeaders.IfMatch, ScimHttpHeaders.IfNoneMatch, ScimHttpHeaders.IfModifiedSince,
            ScimHttpHeaders.IfUnmodifiedSince,
        ];

        private readonly ScimMeBinding? _alias;
        private readonly IScimAsyncAuthority _authority;
        private readonly ReadOnlyMemory<byte> _bytes;
        private readonly ScimAsyncChannel _channel;
        private readonly ScimOperationContext _context;
        private readonly string[]? _exclude;
        private readonly ScimAsyncGrant _grant;
        private readonly string? _id;
        private readonly string[]? _include;
        private readonly string _mediaType;
        private readonly string _method;
        private readonly ScimAsyncOptions _options;
        private readonly ScimResourceOperationRequest _request;
        private readonly IScimAsyncStore _store;
        private readonly string _txn;
        private readonly ScimResourceTypeDefinition _type;
        private string? _subject;

        internal Acceptance(
            (ScimOperationContext Context, ScimResourceOperationRequest Request, ScimAsyncChannel Channel) operation,
            ScimResourceOperationRequest.AsyncWrite write,
            ScimAsyncGrant grant,
            (ScimAsyncOptions Options, IScimAsyncAuthority Authority, IScimAsyncStore Store) services
        )
        {
            (_context, _request, _channel) = operation;
            Access = write.Access;
            _type = write.Type;
            _id = write.Id;
            _grant = grant;
            _bytes = write.Bytes;
            _include = write.Include;
            _exclude = write.Exclude;
            _mediaType = write.MediaType;
            _alias = write.Alias;
            (_options, _authority, _store) = services;
            _method = _context.Method;
            _txn = Guid
                .NewGuid()
                .ToString("N");
        }

        /// <summary>Gets the access of the request, bound to the reference catalog it was accepted under.</summary>
        internal ScimProvisioningAccess Access { get; private set; }

        /// <summary>Gets the transaction identifier of the accepted request.</summary>
        internal string Transaction => _txn;

        /// <summary>Gets the subject the request was accepted for, reserved for a creation.</summary>
        internal string Subject => _subject ?? throw new InvalidOperationException("The request is not accepted.");

        /// <summary>Gets whether the completed result carries credentials and is only released on retrieval.</summary>
        private bool RequiresProtectedResult { get; set; }

        /// <summary>Stores the durable intent under admission and the write budget of the request.</summary>
        internal async Task<bool> AdmitAsync(
            CancellationToken cancellationToken
        )
        {
            await using (await ScimAdmissionGuard
                .EnterAsync(_context, _channel.Admission(), cancellationToken)
                .ConfigureAwait(false))
            {
                var accepted = await ScimOperationBudget
                    .WriteAsync(_context, AcceptAsync, cancellationToken)
                    .ConfigureAwait(false);

                return accepted is not null;
            }
        }

        /// <summary>
        ///     Polls for the completed result until the wait budget runs out. Returns null when the request is
        ///     answered with the accepted state instead.
        /// </summary>
        internal async Task<ScimAsyncResult?> TryReadCompletedAsync(
            ScimAsyncReception reception,
            TimeSpan wait,
            CancellationToken cancellationToken
        )
        {
            if (wait <= TimeSpan.Zero)
            {
                return null;
            }

            var clock = reception.Clock;
            while (!RequiresProtectedResult
                && reception.Elapsed < wait)
            {
                var remaining = wait - reception.Elapsed;
                if (remaining > TimeSpan.Zero)
                {
                    await Task
                        .Delay(
                            remaining < TimeSpan.FromMilliseconds(50)
                                ? remaining
                                : TimeSpan.FromMilliseconds(50),
                            clock,
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                var result = await TryReadResultAsync(
                        _context.Services,
                        _channel.Admission(),
                        ReadCompletedAsync,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (result is not null)
                {
                    return result;
                }
            }

            return null;
        }

        /// <summary>
        ///     Reauthorizes a subject alias, binds the reference catalog and stores the durable intent. Returns the
        ///     accepted subject, or null when the request cannot be accepted asynchronously.
        /// </summary>
        private async Task<string?> AcceptAsync(
            CancellationToken cancellationToken
        )
        {
            if (_alias is not null
                && _id is not null)
            {
                Access = await ScimResourceOperation
                    .ReauthorizeSubjectAsync(
                        _context,
                        _alias,
                        Access,
                        _type,
                        _method,
                        null,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            var boundAccess = ScimAsyncReferenceCatalog.BindForAcceptance(Access, _grant);
            if (boundAccess is null)
            {
                return null;
            }

            Access = boundAccess;
            var data = Data();
            var acceptedId = _id
                ?? (_context.Services.GetService<ScimResourceIdAllocator>() ?? ScimResourceIdAllocator.Default)
                .Allocate(Access.Scope.TenantId, Access.Scope.SourceId, _type.Name);

            var intent = CreateIntent(
                _context.Services,
                Access,
                _type,
                _method,
                _txn,
                acceptedId,
                _bytes,
                data,
                _options,
                null);

            cancellationToken.ThrowIfCancellationRequested();
            await _store
                .AcceptAsync(intent, cancellationToken)
                .ConfigureAwait(false);

            _subject = acceptedId;

            return acceptedId;
        }

        private ScimAsyncData Data()
        {
            var access = Access;
            var bodyOptions = _request.BodyLimits(_context);
            var maximumJsonDepth = bodyOptions.MaximumJsonDepth;
            var sensitive = CheckBody(
                _bytes,
                _type,
                access,
                _method,
                maximumJsonDepth,
                bodyOptions.MaximumPatchOperations,
                bodyOptions.PatchPathLimits);

            return new ScimAsyncData(
                sensitive
                    ? []
                    : _bytes.ToArray(),
                Headers(_request.Conditions),
                _include,
                _exclude,
                _mediaType,
                access.ServiceBase.AbsoluteUri,
                _grant.DisclosureRevision,
                access.CompatibilityProfile,
                sensitive,
                EntraConnectionId: access.Scope.EntraConnectionId,
                MaximumJsonDepth: maximumJsonDepth,
                MaximumPatchOperations: bodyOptions.MaximumPatchOperations,
                PatchPathLimits: bodyOptions.PatchPathLimits,
                DuplicateUse: _context
                    .Get<ScimDuplicateReceipt>()
                    ?.ForPart(null),
                MemberUse: _context.Get<ScimMemberUse>(),
                MemberCarriers: _context.Get<ScimMemberCarrierWrite>(),
                IsMeCreate: _alias is not null && _method == ScimHttpMethods.Post,
                LogicalWrite: access.StrictWritePreconditions
                    ? null
                    : access.LogicalWrite,
                IsSubjectAlias: _alias is not null,
                MeSubjectKey: _alias?.KeyFor(access.Scope))
            {
                CollectionKey = ScimScopedKey.ForCollection(_type),
                ChannelId = access.Scope.ChannelId,
                ReferenceCatalog = ScimAsyncReferenceCatalog.Capture(_context, _channel.Route, access, false),
            };
        }

        /// <summary>
        ///     Keeps the received condition fields by name, each line as received and a missing line as empty.
        /// </summary>
        private static Dictionary<string, string[]> Headers(
            ScimConditionFields conditions
        )
        {
            var headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in s_headers)
            {
                if (Lines(conditions, key) is { } lines)
                {
                    headers[key] = lines
                        .Select(line => line ?? string.Empty)
                        .ToArray();
                }
            }

            return headers;
        }

        private static IReadOnlyList<string?>? Lines(
            ScimConditionFields conditions,
            string key
        ) => key switch
        {
            ScimHttpHeaders.IfMatch => conditions.IfMatch,
            ScimHttpHeaders.IfNoneMatch => conditions.IfNoneMatch,
            ScimHttpHeaders.IfModifiedSince => conditions.IfModifiedSince,
            _ => conditions.IfUnmodifiedSince,
        };

        /// <summary>
        ///     Reads the completed result under a current grant and subject. Returns null while the operation runs or
        ///     when its result carries credentials.
        /// </summary>
        private async Task<ScimAsyncResult?> ReadCompletedAsync(
            CancellationToken cancellationToken
        )
        {
            var final = await _store
                .FindResultAsync(_txn, Access.Scope, cancellationToken)
                .ConfigureAwait(false);

            if (final?.Completed is null)
            {
                return null;
            }

            var current = await _authority
                .ResolveAsync(_context.Caller, _type.Name, _method, Subject, true, cancellationToken)
                .ConfigureAwait(false);

            if (current is null
                || !Matches(current, Access.Scope, _type))
            {
                throw Missing();
            }

            await CheckSubjectReleaseAsync(cancellationToken)
                .ConfigureAwait(false);

            if (final.Removed)
            {
                await VerifyResultReleaseAsync(
                        _authority,
                        _context.Caller,
                        final,
                        current,
                        null,
                        null,
                        cancellationToken)
                    .ConfigureAwait(false);

                throw Removed(_options);
            }

            var opened = OpenResult(_context.Services, final, current);
            await CheckSubjectReleaseAsync(cancellationToken)
                .ConfigureAwait(false);

            await VerifyResultReleaseAsync(
                    _authority,
                    _context.Caller,
                    final,
                    current,
                    null,
                    null,
                    cancellationToken)
                .ConfigureAwait(false);

            RequireLiveResult(_context.Services, final.Completed);
            RequiresProtectedResult = CarriesCredentials(_type, opened);

            return RequiresProtectedResult
                ? null
                : opened;
        }

        /// <summary>Confirms that a subject alias still names the accepted subject before its release.</summary>
        internal async Task CheckSubjectReleaseAsync(
            CancellationToken cancellationToken
        )
        {
            if (_alias is not null)
            {
                await ScimResourceOperation
                    .ReauthorizeSubjectAsync(
                        _context,
                        _alias,
                        Access,
                        _type,
                        _method,
                        _method == ScimHttpMethods.Post
                            ? Subject
                            : null,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }
}
