namespace Doka.Scim.Protocol.Search;

internal static partial class ScimSearchOperation
{
    /// <summary>
    ///     The search grants of one request for every addressed resource type, with what reauthorization and the
    ///     reading of the request need to compare against them.
    /// </summary>
    private sealed class SearchGrants
    {
        private readonly ScimResourceCatalog? _catalog;
        private readonly ScimOperationContext _context;
        private readonly Dictionary<string, GrantedType> _grants = new(StringComparer.Ordinal);
        private readonly ScimSearchOperationRequest _request;
        private Dictionary<string, GrantRevision>? _admittedRevisions;
        private bool _comparingPassword;
        private GrantedType? _primary;

        internal SearchGrants(
            ScimOperationContext context,
            ScimSearchOperationRequest request
        )
        {
            _context = context;
            _request = request;
            _catalog = context.Catalog;
            Resolver = ScimChannelAccessResolver.For(context.Services, context.ChannelId, context.Input);
        }

        /// <summary>Gets the access resolver that grants and reauthorizes every resource type.</summary>
        internal IScimProvisioningAccessResolver Resolver { get; }

        /// <summary>Gets the granted resource types by name.</summary>
        internal IReadOnlyDictionary<string, GrantedType> Granted => _grants;

        /// <summary>Gets the provisioning scope shared by every granted resource type.</summary>
        internal ScimProvisioningScope Scope => Primary.Access.Scope;

        /// <summary>Gets the grant of the first resource type, which carries the shared search configuration.</summary>
        internal GrantedType Primary
            => _primary ?? throw new InvalidOperationException("The search grants are not bound yet.");

        /// <summary>Lets the search filter on the key attribute it resolves, if it resolves one.</summary>
        private ScimProvisioningAccess WithKey(
            ScimProvisioningAccess access
        ) => _context.ResolvableKey is { } key
            ? access.WithResolvableKey(key)
            : access;

        /// <summary>Records the search grant of a resource type the caller may search.</summary>
        internal void Add(
            ScimResourceTypeDefinition type,
            ScimProvisioningAccess access
        )
        {
            access = WithKey(access)
                .WithReferenceCatalog(_catalog)
                .WithManagerDisplayAccess(type, _context.Services, _context.Caller, Resolver)
                .WithMemberMirror(type, _context.Services, _context.Caller);

            _grants.Add(
                type.Name,
                new GrantedType(type, access.BindDisclosure(_context.Services, type), access.EffectiveSearchGrant));
        }

        /// <summary>
        ///     Requires at least one grant, a shared read context and available search options, and binds the scope
        ///     to the access audit.
        /// </summary>
        internal void Bind()
        {
            if (_grants.Count == 0)
            {
                throw new ScimProtocolException(ScimHttpStatusCodes.NotFound, null, "Resource not found.");
            }

            var primary = _grants.Values.First();
            if (_grants.Values.Any(item => !item.Access.HasSameReadContext(primary.Access)))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.ServiceUnavailable,
                    null,
                    "The root search configuration is inconsistent.");
            }

            _primary = primary;
            ScimAccessEvidence.Bind(_context, primary.Access.Scope);
            foreach (var item in _grants.Values)
            {
                ScimRequiredExtensions.Require(_context.Services, item.Type, item.Access);
                ScimSearchGrantOptions.Require(
                    () => _request.LoggerFor(_context, typeof(ScimSearchGrantOptions)),
                    item.Type,
                    item.Grant);
            }

            if (!ScimSearchPrerequisites.CanExecute(
                _context.Services,
                primary.Grant,
                _request.Path.Length == 0,
                _grants.Values.Any(item => ScimSearchPrerequisites.IsDevice(item.Type))))
            {
                throw Unavailable();
            }
        }

        /// <summary>
        ///     Resolves the pagination common to every granted type under the service configuration, the policy key
        ///     of the primary grant and whether the cursor services are present when cursors are allowed, and
        ///     records the admitted grant revisions.
        /// </summary>
        internal (ScimSearchOptions Options, string Policy, bool? CursorAvailable) ResolveOptions(
            ScimServiceCapabilities? service
        )
        {
            var primary = Primary;
            var options = _grants.Count == 1
                ? RequirePagination(primary, service)
                : CommonRootOptions(
                    _grants
                        .Values
                        .Select(item => (item.Grant, RequirePagination(item, service)))
                        .ToArray())
                ?? throw new ScimProtocolException(
                    ScimHttpStatusCodes.ServiceUnavailable,
                    null,
                    "The root search configuration is inconsistent.");

            if (_context.OwnQuery)
            {
                // WHY: Filter and sort support, cursors and total estimates are agreements with clients. A query of the
                // provider needs its filter, its order and an exact total whatever the host offers to them.
                options = options with
                {
                    AllowFilter = true,
                    AllowSort = true,
                    AllowCursor = false,
                    AllowOffset = true,
                    DefaultMethod = ScimPaginationMethod.Offset,
                };
            }

            var policy = SettingsKey(primary.Grant, primary.Grant.Options);
            bool? cursorAvailable = options.AllowCursor
                ? ScimSearchPrerequisites.MissingCursor(_context.Services)
                    .Length
                == 0
                : null;

            if (cursorAvailable == false)
            {
                // WHY: Without cursor services an unset default falls back to index pagination, but a cursor default
                // the host named on purpose cannot be honored and must not be replaced silently.
                if (!options.AllowOffset
                    || _grants.Values.Any(item => item.Grant.Options.DefaultMethod == ScimPaginationMethod.Cursor))
                {
                    throw Unavailable();
                }

                options = options with { DefaultMethod = ScimPaginationMethod.Offset };
            }

            _admittedRevisions = Revisions(_grants.Values, null);

            return (options, policy, cursorAvailable);
        }

        private ScimSearchOptions RequirePagination(
            GrantedType item,
            ScimServiceCapabilities? service
        ) => ScimSearchCapabilities.Effective(
                () => _request.LoggerFor(_context, typeof(ScimSearchCapabilities)),
                item.Type.Name,
                item.Grant.Options,
                service)
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                ScimSearchCapabilities.DefaultIsDisabled(item.Grant.Options, service)
                    ? "The configured search operation is unavailable."
                    : "The service and resource search configuration have no common pagination method.");

        /// <summary>
        ///     Gets whether a filter or sort path names a field that every granted type defining it hides: the caller
        ///     can neither read nor write it there.
        /// </summary>
        internal bool IsHidden(
            ScimFilterPath path
        )
        {
            var defined = false;
            foreach (var item in _grants.Values)
            {
                if (path.ResolveSchema(item.Type) is not { } schema
                    || !item.Type.TryResolveAttribute(path.Schema, path.Attribute, null, out var parent)
                    || !item.Type.TryResolveAttribute(path.Schema, path.Attribute, path.SubAttribute, out var leaf))
                {
                    continue;
                }

                defined = true;
                var scope = item.Access.Scope;

                bool Hidden(
                    string field
                ) => !scope.CanReadField(schema.Id, field) && !scope.CanWriteField(schema.Id, field);

                if (!Hidden(parent.Name)
                    && (path.SubAttribute is null || !Hidden(parent.Name + "." + leaf.Name)))
                {
                    return false;
                }
            }

            return defined;
        }

        /// <summary>
        ///     Marks the search as comparing confidential credentials, which reauthorization checks again.
        /// </summary>
        internal void ComparePasswords() => _comparingPassword = true;

        /// <summary>Gets the granted types in the ordinal order of their names.</summary>
        internal GrantedType[] Ordered() => _grants
            .Values
            .OrderBy(item => item.Type.Name, StringComparer.Ordinal)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        /// <summary>
        ///     Confirms that every grant still holds with the same read context, disclosure and revision, including
        ///     the manager display grants that the results released.
        /// </summary>
        internal async Task<bool> ReauthorizeAsync(
            CancellationToken cancellationToken
        )
        {
            var admittedRevisions = _admittedRevisions
                ?? throw new InvalidOperationException("The search options are not resolved yet.");

            foreach (var original in _grants.Values)
            {
                var current = await Resolver
                    .ResolveAsync(
                        _context.Caller,
                        original.Type,
                        ScimProvisioningOperation.Search,
                        null,
                        cancellationToken)
                    .ConfigureAwait(false);

                // WHY: The rights are compared with those of the first authorization, which already include the key
                // attribute of a channel search.
                current = current is null
                    ? null
                    : WithKey(current)
                        .WithReferenceCatalog(_catalog);

                if (current is null
                    || !current.HasSameReadContext(original.Access)
                    || !current.CanReadSchema(original.Type.BaseSchema.Id)
                    || !current.CanReadField(original.Type.BaseSchema.Id, ScimAttributeNames.Id)
                    || !current.CanReadField(original.Type.BaseSchema.Id, ScimAttributeNames.Schemas)
                    || (_comparingPassword
                        && original.Type.BaseSchema.Id == ScimIdentitySchemas.User.Id
                        && !ScimPasswordCandidateAdmission.IsAuthorized(_context.Services, current.Scope))
                    || RevisionOf(
                        new GrantedType(
                            original.Type,
                            current.BindDisclosure(_context.Services, original.Type),
                            current.EffectiveSearchGrant),
                        null)
                    != admittedRevisions[original.Type.Name])
                {
                    return false;
                }

                await current
                    .EnsureProfileAsync(_context.Services, cancellationToken)
                    .ConfigureAwait(false);

                var released = current
                    .WithManagerDisplayAccess(original.Type, _context.Services, _context.Caller, Resolver)
                    .WithMemberMirror(original.Type, _context.Services, _context.Caller);

                if (!await original
                    .Access
                    .ManagerGrantsCurrentAsync(released, cancellationToken)
                    .ConfigureAwait(false))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        ///     Reads the search request from the query or the POST body. A malformed request still consumes search
        ///     rate before its error is reported.
        /// </summary>
        internal async Task<(ScimSearchRequest Request, int CursorBudget)> ReadSearchAsync(
            ScimSearchOptions options,
            CancellationToken cancellationToken
        )
        {
            var scope = Scope;
            var request = _request;
            try
            {
                // WHY: The host limit applies to every SCIM route; a search grant can only lower it, so a host that
                // raises the limit does not leave searches at a smaller default.
                var hostLimit = request.MaximumRequestTargetBytes;
                var available = request.ReadCursorBudget(
                    _grants.Values.Min(item => Math.Min(item.Grant.MaximumRequestTargetBytes ?? hostLimit, hostLimit)),
                    _grants.Values.Min(item => item.Grant.MaximumCursorBytes));

                ReadOnlyMemory<byte>? body = null;
                if (request.IsPost)
                {
                    body = await request
                        .ReadBodyAsync(request.MaximumBodyBytes, cancellationToken)
                        .ConfigureAwait(false);

                    body = ScimDuplicateAgreement.Apply(
                        _context,
                        scope.TenantId,
                        scope.SourceId,
                        request.Path + "/.search",
                        request.Types,
                        body.Value,
                        request.BodyLimits);
                }

                var query = request.ReadQuery();

                return (ScimSearchRequest.ParseHttp(
                    query,
                    body,
                    options,
                    request.BodyLimits(_context)
                        .MaximumJsonDepth,
                    request.ReadProjection), available);
            }
            catch (ScimProtocolException)
            {
                using var charged = await ScimSearchRateAdmission
                    .AcquireAsync(_context, request.RateLimiter, scope, ReauthorizeAsync, 0, cancellationToken)
                    .ConfigureAwait(false);

                throw;
            }
        }
    }
}
