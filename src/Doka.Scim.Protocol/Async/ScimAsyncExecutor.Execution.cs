namespace Doka.Scim.Protocol.Async;

internal sealed partial class ScimAsyncExecutor
{
    /// <summary>
    ///     The state of one durable operation from its restored authorization to its terminal result. It owns what
    ///     the authorization checks, the rejection and the protected completion share, so each step reads the
    ///     current value.
    /// </summary>
    private sealed partial class Execution
    {
        private readonly DateTimeOffset _accepted;
        private readonly IScimAsyncAuthority _authority;
        private readonly string _collectionKey;
        private readonly CyclePart? _cycle;
        private readonly bool _denied;
        private readonly ScimAsyncGrant _grant;
        private readonly string? _id;
        private readonly bool _includeBody;
        private readonly ScimAsyncIntent _intent;
        private readonly string _location;
        private readonly IServiceProvider _services;
        private readonly IScimAsyncStore _store;
        private readonly ScimResourceTypeDefinition _type;
        private readonly ScimAsyncExecutor _worker;
        private bool _catalogChecked;
        private string? _meSubjectKey;
        private string[] _passed;
        private ScimProvisioningScope? _resultScope;

        private Execution(
            ScimAsyncExecutor worker,
            IServiceProvider services,
            ScimAsyncRecord record,
            ScimAsyncData data,
            CyclePart? cycle,
            IScimAsyncStore store,
            IScimAsyncAuthority authority,
            ClaimsPrincipal? caller,
            ScimAsyncGrant grant,
            bool denied,
            string collectionKey
        )
        {
            _worker = worker;
            _services = services;
            _intent = record.Intent;
            _accepted = record.Accepted;
            Data = data;
            _cycle = cycle;
            _passed = cycle?.Passed ?? [];
            _store = store;
            _authority = authority;
            Caller = caller;
            _id = OperationId(_intent);
            _denied = denied;
            _grant = grant;
            _type = grant.ResourceType;
            _collectionKey = collectionKey;
            _location = ScimServiceBase.ResourceLocation(Data.ServiceBase, _type, _intent.SubjectId);
            _includeBody = worker._options.IncludeSuccessBody;
        }

        /// <summary>Gets the original caller as restored by the host, or null when it is gone.</summary>
        internal ClaimsPrincipal? Caller { get; }

        /// <summary>Gets whether the grant is the host's confirmed denial instead of a current authorization.</summary>
        internal bool Denied => _denied;

        /// <summary>Gets the restored grant that the stored operation is bound to.</summary>
        internal ScimAsyncGrant Grant => _grant;

        /// <summary>The stored request, with its protected body opened once the write is about to run.</summary>
        internal ScimAsyncData Data { get; private set; }

        /// <summary>Gets whether the write addresses the subject alias of an existing resource.</summary>
        internal bool BoundSubject => Data is { IsSubjectAlias: true, IsMeCreate: false };

        /// <summary>Gets whether the operation is older than its retry lifetime.</summary>
        internal bool Expired => _worker.IsExpired(_accepted);

        /// <summary>Gets the addressed resource identifier, which a creation does not have yet.</summary>
        internal static string? OperationId(
            ScimAsyncIntent intent
        ) => intent.Method == ScimHttpMethods.Post
            ? null
            : intent.SubjectId;

        /// <summary>
        ///     Binds the restored grant to the stored operation, or returns null when it names another resource type
        ///     or collection. Such an operation is left alone.
        /// </summary>
        internal static Execution? TryBind(
            ScimAsyncExecutor worker,
            IServiceProvider services,
            ScimAsyncRecord record,
            ScimAsyncData data,
            CyclePart? cycle,
            IScimAsyncStore store,
            IScimAsyncAuthority authority,
            ClaimsPrincipal? caller,
            ScimAsyncGrant? grant,
            bool denied
        )
        {
            var intent = record.Intent;
            if (grant is null
                || !ScimAsyncRequests.Matches(grant, intent.Scope, grant.ResourceType)
                || grant.ResourceType.Name != intent.ResourceType)
            {
                return null;
            }

            var collectionKey = ScimScopedKey.ForCollection(grant.ResourceType);
            if (data.CollectionKey != collectionKey
                || intent.CollectionKey != collectionKey)
            {
                return null;
            }

            return new Execution(
                worker,
                services,
                record,
                data,
                cycle,
                store,
                authority,
                caller,
                grant,
                denied,
                collectionKey);
        }

        /// <summary>Restores the current access of a caller under the stored reference catalog.</summary>
        internal async Task<ScimProvisioningAccess?> RestoreAccessAsync(
            ClaimsPrincipal principal,
            ScimAsyncGrant current,
            ScimAsyncData operationData,
            CancellationToken cancellationToken
        )
        {
            var currentAccess = await ScimResourceOperation
                .AuthorizeAsync(
                    _services,
                    principal,
                    operationData.ChannelId,
                    ScimChannelKind.Scim,
                    _type,
                    _intent.Method,
                    _id,
                    cancellationToken)
                .ConfigureAwait(false);

            var binding = await ScimAsyncReferenceCatalog
                .ResolveAsync(
                    _services,
                    _worker._host.MountedCatalogs,
                    principal,
                    currentAccess.Scope,
                    current,
                    operationData,
                    _intent,
                    cancellationToken)
                .ConfigureAwait(false);

            return binding.Matches
                ? currentAccess.WithReferenceCatalog(binding.Catalog)
                : null;
        }

        /// <summary>Records that the reference catalog of the restored access was checked.</summary>
        internal void MarkCatalogChecked() => _catalogChecked = true;

        /// <summary>
        ///     Returns false while an earlier part of the Bulk request is still open or another attempt completed this
        ///     one, and true for an operation outside a Bulk request.
        /// </summary>
        internal async Task<bool> CheckEarlierBulkPartsAsync(
            CyclePart? cycle,
            CancellationToken cancellationToken
        )
        {
            if (_intent.BatchSlot is not { } slot
                || Data.Part is not { } part)
            {
                return true;
            }

            if (cycle is not null)
            {
                return CheckEarlierBulkParts(cycle.Entries, slot, part);
            }

            var entries = await _store
                .DirectoryAsync(slot.Directory, _intent.Scope, cancellationToken)
                .ConfigureAwait(false);

            if (entries.Any(entry => entry.Slot.OriginalIndex == slot.OriginalIndex && entry.Failed is not null))
            {
                return false;
            }

            if (Expired)
            {
                (entries, _passed) = await _worker
                    .PassUnavailableAsync(_intent.Scope, entries, slot.ExecutionOrder, [], cancellationToken)
                    .ConfigureAwait(false);
            }

            return CheckEarlierBulkParts(entries, slot, part);
        }

        /// <summary>
        ///     Returns false while an earlier part of the Bulk request is still open. Throws when an earlier failure
        ///     decides this part: the error threshold, its own recorded failure or an unresolved reference.
        /// </summary>
        private bool CheckEarlierBulkParts(
            IReadOnlyList<ScimAsyncBatchEntry> entries,
            ScimAsyncBatchSlot slot,
            ScimAsyncPartData part
        )
        {
            RequireNoLaterDecision(entries, slot);
            var order = _cycle?.FirstExecutionOrder ?? slot.ExecutionOrder;
            var failures = 0;

            // WHY: Index access avoids the enumerator behind the list interface.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry.Slot.ExecutionOrder >= order)
                {
                    continue;
                }

                if (entry.Failed is null)
                {
                    _worker.AwaitEarlierPart(_intent);

                    return false;
                }

                if (entry.Failed.Value)
                {
                    failures++;
                }
            }

            if (part.FailOnErrors is > 0
                && failures >= part.FailOnErrors.Value)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.FailedDependency,
                    null,
                    "The Bulk error threshold was reached before this operation.");
            }

            if (part.FailedStatus.HasValue)
            {
                throw new ScimProtocolException(
                    part.FailedStatus.Value,
                    part.FailedType,
                    part.FailedDetail ?? "Invalid Bulk operation.");
            }

            if (entries.Any(entry => entry.Failed == true && part.Dependencies.Contains(entry.Slot.OriginalIndex)))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidValue,
                    "A Bulk reference could not be resolved.");
            }

            return true;
        }

        /// <summary>
        ///     Opens the separately protected body of a sensitive request and resolves the subject key of the write.
        ///     Returns the key that an unbound creation of the caller's own resource must still claim, if any.
        /// </summary>
        internal string? OpenInput(
            ScimProvisioningAccess access
        )
        {
            if (Data.Sensitive)
            {
                if (_intent.ProtectedSensitiveBody is null
                    || _intent.SensitiveBodyExpires <= _worker._clock.GetUtcNow())
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.Conflict,
                        null,
                        "The protected input has expired.");
                }

                Data = Data with
                {
                    Body = ScimAsyncRequests
                        .Protector(_services, _intent.Scope, _intent.TransactionId, "sensitive")
                        .Unprotect(_intent.ProtectedSensitiveBody),
                };
            }

            _meSubjectKey = Data.MeSubjectKey
                ?? (Data.IsMeCreate
                    ? access.Scope.ActorId
                    : null);

            return Data.IsMeCreate
                ? _meSubjectKey
                : null;
        }

        /// <summary>Confirms that the subject alias still names the addressed resource for this caller.</summary>
        internal async Task ValidateSubjectAsync(
            ClaimsPrincipal subjectCaller,
            ScimProvisioningAccess subjectAccess,
            CancellationToken cancellationToken
        )
        {
            if (subjectAccess.Capabilities?.Me == false)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.NotImplemented,
                    null,
                    "The subject alias is disabled.");
            }

            var operation = _intent.Method switch
            {
                ScimHttpMethods.Put => ScimProvisioningOperation.Replace,
                ScimHttpMethods.Patch => ScimProvisioningOperation.Patch,
                _ => ScimProvisioningOperation.Delete,
            };

            var resolver = _services.GetService<IScimMeResolver>();
            var subject = resolver is null
                ? null
                : await resolver
                    .ResolveAsync(subjectCaller, operation, cancellationToken)
                    .ConfigureAwait(false);

            if (subject is null
                || subject.ResourceId != _id
                || subject.TenantId != subjectAccess.Scope.TenantId
                || subject.SourceId != subjectAccess.Scope.SourceId
                || subject.ResourceType != _type
                || subject.RedirectToResource
                || subject.KeyFor(subjectAccess.Scope) != _meSubjectKey)
            {
                throw new ScimProtocolException(ScimHttpStatusCodes.NotFound, null, "Resource not found.");
            }
        }

        /// <summary>
        ///     Checks that the original provisioning context still holds and prepares the write under the restored
        ///     access of the original caller.
        /// </summary>
        internal Write Prepare(
            ClaimsPrincipal caller,
            ScimProvisioningAccess access
        )
        {
            if (!ScimDuplicateAgreement.StillAuthorized(_services, caller, access.Scope, Data.DuplicateUse)
                || !ScimMemberAgreement.StillAuthorized(_services, caller, access.Scope, Data.MemberUse)
                || !ScimAsyncRequests.Matches(_grant, access.Scope, _type)
                || Data.ServiceBase != access.ServiceBase.AbsoluteUri
                || Data.EntraConnectionId != access.Scope.EntraConnectionId
                || Data.DisclosureRevision != _grant.DisclosureRevision
                || Data.Profile != access.CompatibilityProfile)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.Forbidden,
                    null,
                    "The original provisioning context is unavailable.");
            }

            return new Write(this, caller, access);
        }

        private bool HasExecutionBinding(
            [NotNullWhen(true)] ScimAsyncGrant? current
        ) => current is not null
            && ScimAsyncRequests.Matches(current, _intent.Scope, current.ResourceType)
            && ScimScopedKey.ForCollection(current.ResourceType) == _collectionKey;
    }
}
