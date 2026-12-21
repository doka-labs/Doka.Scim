namespace Doka.Scim.Protocol.Async;

internal static partial class ScimAsyncBulkRequests
{
    /// <summary>
    ///     One Bulk request accepted for asynchronous execution: its durable parts, the subject aliases they were
    ///     authorized through, and the wait for their completion within the preferred budget.
    /// </summary>
    private sealed partial class Acceptance
    {
        private readonly List<(ScimMeBinding Subject, ScimProvisioningAccess Access, ScimBulkCommand Command)>
            _aliases = [];

        private readonly IScimAsyncAuthority _authority;
        private readonly ScimBulkBinding _binding;
        private readonly ScimBodyLimits _bodyOptions;
        private readonly ScimAsyncChannel _channel;
        private readonly ScimOperationContext _context;
        private readonly string _directoryUri;
        private readonly ScimDiscoveryAccess _discovery;
        private readonly Dictionary<ScimAsyncBulkPart, ScimMemberUse> _memberUses = [];
        private readonly ScimAsyncOptions _options;
        private readonly IReadOnlyList<ScimAsyncBulkPart> _plan;
        private readonly ScimBulkRequest _request;
        private readonly IScimAsyncStore _store;
        private readonly string _txn;
        private bool _preferred;
        private ScimAsyncReception? _reception;
        private bool _requiresProtectedResult;
        private TimeSpan? _wait;
        private TimeSpan _waitBudget;

        internal Acceptance(
            (ScimOperationContext Context, ScimAsyncChannel Channel) operation,
            ScimDiscoveryAccess discovery,
            ScimBulkRequest request,
            ScimBulkBinding binding,
            ScimBodyLimits bodyOptions,
            IScimAsyncAuthority authority,
            IScimAsyncStore store,
            ScimAsyncOptions options,
            IReadOnlyList<ScimAsyncBulkPart> plan
        )
        {
            (_context, _channel) = operation;
            _discovery = discovery;
            _request = request;
            _binding = binding;
            _bodyOptions = bodyOptions;
            _authority = authority;
            _store = store;
            _options = options;
            _plan = plan;
            _txn = Guid
                .NewGuid()
                .ToString("N");

            _directoryUri = discovery.ServiceBase.AbsoluteUri.TrimEnd('/') + "/AsyncResults/" + _txn;
            Requests = new List<ScimAsyncIntent>(plan.Count);
        }

        /// <summary>Gets the durable intents of the accepted parts in plan order.</summary>
        internal List<ScimAsyncIntent> Requests { get; }

        /// <summary>
        ///     Adds the durable intent of every planned part under its restored grant and access. Returns false when a
        ///     part cannot run asynchronously, so the whole request takes the normal Bulk pipeline.
        /// </summary>
        internal async Task<bool> TryAddPartsAsync(
            CancellationToken cancellationToken
        )
        {
            // WHY: Index access avoids the enumerator behind the list interface.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var i = 0; i < _plan.Count; i++)
            {
                var part = _plan[i];
                var cmd = part.Command;
                var alias = _binding.SubjectFor(cmd);
                if (_request.Entries[part.OriginalIndex].IsSubjectAlias
                    && (alias is null || alias.RedirectToResource))
                {
                    return false;
                }

                var grant = await _authority
                    .ResolveAsync(
                        _context.Caller,
                        cmd.ResourceType.Name,
                        cmd.Method,
                        cmd.ResourceId,
                        false,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (grant is null
                    || grant.Scope.TenantId != _discovery.TenantId
                    || grant.Scope.SourceId != _discovery.SourceId)
                {
                    return false;
                }

                ScimProvisioningAccess access;
                try
                {
                    access = await ScimBulkOperation
                        .EnsureAccessAsync(_context, cmd, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (ScimProtocolException)
                {
                    // WHY: A request without an authorized historical subject completes through the normal Bulk
                    // pipeline.
                    return false;
                }

                if (!TryAdd(part, alias, grant, access))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        ///     Adds the durable intent of one part under its restored grant and access. Returns false when the part
        ///     cannot run asynchronously, so the whole request takes the normal Bulk pipeline.
        /// </summary>
        private bool TryAdd(
            ScimAsyncBulkPart part,
            ScimMeBinding? alias,
            ScimAsyncGrant grant,
            ScimProvisioningAccess access
        )
        {
            var cmd = part.Command;
            if (!ScimAsyncRequests.Matches(grant, access.Scope, cmd.ResourceType))
            {
                return false;
            }

            var boundAccess = ScimAsyncReferenceCatalog.BindForAcceptance(access, grant);
            if (boundAccess is null)
            {
                return false;
            }

            access = boundAccess;

            if (alias is not null)
            {
                _aliases.Add((alias, access, cmd));
            }

            if (CheckBody(part, access) is not { } checkedBody)
            {
                return false;
            }

            var (body, failure, sensitive) = checkedBody;
            Requests.Add(
                ScimAsyncRequests.CreateIntent(
                    _context.Services,
                    access,
                    cmd.ResourceType,
                    cmd.Method,
                    ScimSecurityEvents.BulkTransaction(_txn, part.OriginalIndex),
                    part.SubjectId,
                    body,
                    State(
                        part,
                        alias,
                        grant,
                        access,
                        body,
                        failure,
                        sensitive),
                    _options,
                    new ScimAsyncBatchSlot(_txn, part.OriginalIndex, part.ExecutionOrder, _directoryUri)));

            return true;
        }

        /// <summary>
        ///     Checks the body of the part, keeping a validation failure as the planned result of the part. Returns
        ///     null when the body needs a capability that only the normal pipeline offers.
        /// </summary>
        private (byte[] Body, ScimProtocolException? Failure, bool Sensitive)? CheckBody(
            ScimAsyncBulkPart part,
            ScimProvisioningAccess access
        )
        {
            var cmd = part.Command;
            var body = cmd.CopyDataUtf8();
            var failure = part.Failure;
            if (failure is null)
            {
                try
                {
                    // WHY: The Bulk request was mapped before planning; only undefined members are checked here.
                    body = ScimUnknownMemberNotice.Check(
                        _context.Services,
                        _context.Caller,
                        access,
                        cmd.ResourceType,
                        cmd.Method,
                        body,
                        _binding.MaximumJsonDepth);

                    if (_binding.MemberUseFor(cmd.OriginalIndex) is { } usage)
                    {
                        _memberUses[part] = usage;
                    }
                }
                catch (ScimProtocolException error)
                {
                    failure = error;
                }
            }

            var sensitive = false;
            if (failure is null)
            {
                try
                {
                    sensitive = ScimAsyncRequests.CheckBody(
                        body,
                        cmd.ResourceType,
                        access,
                        cmd.Method,
                        _binding.MaximumJsonDepth,
                        _bodyOptions.MaximumPatchOperations,
                        _bodyOptions.PatchPathLimits);
                }
                catch (ScimProtocolException error) when (error.Status == ScimHttpStatusCodes.NotImplemented)
                {
                    return null;
                }
                catch (ScimProtocolException error)
                {
                    failure = error;
                }
            }

            if (failure is not null)
            {
                body = [];
            }

            return (body, failure, sensitive);
        }

        private ScimAsyncData State(
            ScimAsyncBulkPart part,
            ScimMeBinding? alias,
            ScimAsyncGrant grant,
            ScimProvisioningAccess access,
            byte[] body,
            ScimProtocolException? failure,
            bool sensitive
        )
        {
            var cmd = part.Command;
            var definition = new ScimAsyncPartData(
                part.BulkId,
                cmd.Version,

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                part.Dependencies.ToArray(),
                part.FailOnErrors,
                failure?.Status,
                failure?.ScimType,
                failure?.Message,
                part.Cycle.Count == 0
                    ? null

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    : part.Cycle.ToArray());

            return new ScimAsyncData(
                sensitive
                    ? []
                    : body,
                [],
                _binding.Include,
                _binding.Exclude,
                "application/scim+json",
                _discovery.ServiceBase.AbsoluteUri,
                grant.DisclosureRevision,
                access.CompatibilityProfile,
                sensitive,
                _binding.MaximumJsonDepth,
                _bodyOptions.MaximumPatchOperations,
                _bodyOptions.PatchPathLimits,
                definition,
                access.Scope.EntraConnectionId,
                _context
                    .Get<ScimDuplicateReceipt>()
                    ?.ForPart(part.OriginalIndex),
                LogicalWrite: access.StrictWritePreconditions
                    ? null
                    : access.LogicalWrite,
                IsSubjectAlias: alias is not null,
                MeSubjectKey: alias?.KeyFor(access.Scope),
                MemberUse: _memberUses.GetValueOrDefault(part),
                MemberCarriers: _binding.MemberCarriersFor(part.Command.OriginalIndex))
            {
                CollectionKey = ScimScopedKey.ForCollection(cmd.ResourceType),
                ChannelId = access.Scope.ChannelId,
                ReferenceCatalog = ScimAsyncReferenceCatalog.Capture(_context, _channel.Route, access, true),
            };
        }

        /// <summary>Confirms that every subject alias still names the resource its part was accepted for.</summary>
        internal async Task ReauthorizeAliasesAsync(
            CancellationToken cancellationToken
        )
        {
            // WHY: The indexable collection is walked by index; the body leaves it unchanged.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var i = 0; i < _aliases.Count; i++)
            {
                var (subject, access, command) = _aliases[i];
                await ScimResourceOperation
                    .ReauthorizeSubjectAsync(
                        _context,
                        subject,
                        access,
                        command.ResourceType,
                        command.Method,
                        null,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        /// <summary>Starts the wait budget for the completion once the parts are durable.</summary>
        internal void StartWaiting(
            bool preferred,
            TimeSpan? wait
        )
        {
            _preferred = preferred;
            _wait = wait;
            _waitBudget = ScimAsyncRequests.WaitBudget(_options, preferred, wait);
            _reception = _channel.Reception();
        }

        /// <summary>
        ///     Answers with the complete Bulk response when every part completes within the wait budget, and
        ///     otherwise with the accepted state and the result directory.
        /// </summary>
        internal async Task<ScimBulkOperationOutcome> RespondAsync(
            CancellationToken cancellationToken
        )
        {
            var reception = _reception ?? throw new InvalidOperationException("The wait has not started.");
            var clock = reception.Clock;

            while (reception.Elapsed < _waitBudget)
            {
                var result = await ScimAsyncRequests
                    .TryReadResultAsync(_context.Services, _channel.Admission(), ReadCompletedAsync, cancellationToken)
                    .ConfigureAwait(false);

                if (result is not null)
                {
                    return new ScimBulkOperationOutcome
                    {
                        Answer = ScimBulkOperationAnswer.Result,
                        Result = result,
                    };
                }

                if (_requiresProtectedResult)
                {
                    break;
                }

                var remaining = _waitBudget - reception.Elapsed;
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
            }

            await ReauthorizeAliasesAsync(cancellationToken)
                .ConfigureAwait(false);

            return new ScimBulkOperationOutcome
            {
                Answer = ScimBulkOperationAnswer.Accepted,

                // WHY: RFC 9967 section 2.5.1.1 requires the Location of an accepted request to be a URI that
                // returns the completion event or the normal SCIM location. A Bulk request has no single
                // resource, so Location names the completion of operation 0 and a Link header names the result
                // directory of all operations.
                // https://www.rfc-editor.org/rfc/rfc9967#section-2.5.1.1
                Accepted = new ScimAsyncAccepted(
                    _txn,
                    _directoryUri + "/0",
                    _preferred,
                    _wait.HasValue
                        ? _waitBudget
                        : null,
                    _directoryUri),
            };
        }
    }
}
