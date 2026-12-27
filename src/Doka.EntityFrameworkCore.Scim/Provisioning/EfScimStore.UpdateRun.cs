namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    /// <summary>
    ///     Owns the state of one staged replacement or patch: the current resource, the protected values it holds,
    ///     the requested and server-assigned fields and the staged protected changes.
    /// </summary>
    private sealed partial class UpdateRun
    {
        private readonly ScimFilterEvaluator _evaluator;
        private readonly ScimWriteGuard? _guard;
        private readonly string _id;
        private readonly string _operation;
        private readonly ScimResourceInput? _replacement;
        private readonly ScimProvisioningScope _scope;
        private readonly ScimCreateSession _session;
        private readonly EfScimStore<TContext> _store;
        private readonly ScimResourceTypeDefinition _type;
        private HashSet<string> _assigned = [];
        private ImmutableArray<ScimWriteOnlyInput> _changes = [];
        private ScimPreparedCredentialChange? _credential;
        private ImmutableArray<ScimWriteOnlyInput> _credentials = [];
        private (ScimResourceRecord Row, ScimResourceSnapshot Snapshot) _current;
        private ImmutableArray<ScimWriteOnlyInput> _customInputs = [];
        private JsonObject _desired = [];
        private bool _existingBle;
        private JsonElement _fields;
        private ImmutableArray<ScimWriteOnlyInput> _generatedPrivate = [];
        private AttributeGeneration? _generation;
        private Dictionary<string, ScimResourceRecord>? _membershipTargets;
        private ScimPatchResult? _patchResult;
        private JsonObject _previous = [];
        private ImmutableArray<ScimPatchOperation> _publicationPatch;
        private Dictionary<string, JsonElement> _storedPrivate = [];
        private ScimUser? _user;

        public UpdateRun(
            EfScimStore<TContext> store,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string id,
            ScimWriteGuard? guard,
            ScimResourceInput? replacement,
            string operation,
            ImmutableArray<ScimPatchOperation> publicationPatch,
            ScimCreateSession session
        )
        {
            _store = store;
            _scope = scope;
            _type = type;
            _id = id;
            _guard = guard;
            _replacement = replacement;
            _operation = operation;
            _publicationPatch = publicationPatch;
            _session = session;
            _evaluator = store.ReferenceEvaluator(scope, type);
        }

        /// <summary>
        ///     Loads the current resource and applies the write guard; returns the confirmed representation when a
        ///     failed precondition belongs to a write this caller already applied.
        /// </summary>
        public async Task<ScimResourceSnapshot?> LoadAsync(
            CancellationToken cancellationToken
        )
        {
            ScimGrantedSnapshot.RequireIdentity(_scope, _type);
            if (!_publicationPatch.IsDefaultOrEmpty)
            {
                ScimSubmittedFields.CheckPatch(_scope, _publicationPatch);
                _store.AuthorizePatchSelectors(_scope, _type, _id, _publicationPatch, _session);
            }

            await ScimReferenceSource
                .EnsureAsync(_store._context, _scope, _session, cancellationToken)
                .ConfigureAwait(false);

            _current = await _store
                .RequiredAsync(
                    _scope,
                    _type,
                    _id,
                    null,
                    _operation == "patch"
                        ? ScimDeviceAccessMode.Patch
                        : ScimDeviceAccessMode.Replace,
                    cancellationToken)
                .ConfigureAwait(false);

            return _guard is null
                ? null
                : await GuardAsync(_guard, cancellationToken)
                    .ConfigureAwait(false);
        }

        /// <summary>Loads the user row, the assigned protected paths and the stored private values.</summary>
        public async Task LoadProtectedAsync(
            CancellationToken cancellationToken
        )
        {
            _user = IsUser(_type)
                ? await _store
                    .RequiredDetailAsync<ScimUser>(_current.Row, cancellationToken)
                    .ConfigureAwait(false)
                : null;

            _assigned = await ScimDeviceCredentialStore
                .GetAssignedPathsAsync(_store._context, _scope, _type, _id, cancellationToken)
                .ConfigureAwait(false);

            _storedPrivate = await _store
                ._private
                .LoadAsync(_store._context, _scope, _current.Row, _type, cancellationToken)
                .ConfigureAwait(false);

            _assigned.UnionWith(_storedPrivate.Keys);
            if (_user?.PasswordVerifier is not null)
            {
                _assigned.Add("/password");
            }
        }

        /// <summary>
        ///     Applies the patch or the replacement and derives the desired body, keeping server fields, enterprise
        ///     endpoints and an existing default Bluetooth address.
        /// </summary>
        public async Task ApplyInputAsync(
            CancellationToken cancellationToken
        )
        {
            await ApplyOwnFieldsAsync(cancellationToken)
                .ConfigureAwait(false);

            _membershipTargets = _publicationPatch is { IsDefaultOrEmpty: false, Length: > 1 } && IsGroup(_type)
                ? new Dictionary<string, ScimResourceRecord>(StringComparer.Ordinal)
                : null;

            // WHY: Elements the channel may neither read nor write do not exist for it, so its PATCH filters and its
            // replacement work on the resource without them; the stored elements return afterwards.
            var view = _current.Snapshot with
            {
                Resource = ScimChannelElements.WithoutHidden(_scope, _type, _current.Snapshot.Resource),
            };

            var (input, changes, patchResult) = _replacement is null
                ? await _store
                    .ApplyPatchAsync(
                        _scope,
                        _type,
                        _publicationPatch,
                        view,
                        _current.Row,
                        _assigned,
                        _storedPrivate,
                        _evaluator,
                        _membershipTargets,
                        cancellationToken)
                    .ConfigureAwait(false)
                : ApplyReplacement(
                    _scope,
                    _type,
                    _replacement,
                    view,
                    _assigned,
                    _evaluator,
                    _session.AppliedPutRules);

            (_changes, _patchResult) = (changes, patchResult);
            (_credentials, _customInputs) = SplitInputs(_type, changes);
            _desired = CanonicalBody(input.WritableAttributes, _type);
            _previous = CanonicalBody(_current.Snapshot.Resource, _type);
            RetainServerFields(_type, _previous, _desired);
            ScimFieldWriteAuthorization.KeepEqualValues(_scope, _type, _previous, _desired, _evaluator, _restored);
            ScimChannelElements.Retain(_scope, _type, _previous, _desired, _replacement is not null);
            ScimChannelElements.KeepEqual(_scope, _type, _previous, _desired, _evaluator, _restored);
            ScimFieldWriteAuthorization.KeepEqualElements(
                _scope,
                _type,
                _previous,
                _desired,
                _patchResult,
                _evaluator,
                _restored);

            // WHY: The elements hidden from the channel are back in their lists by now, so a kept list has them once.
            KeepValues();

            ScimCustomCredentialStore.RetainServerExtensions(_type, _desired, _storedPrivate.Keys);
            _scope.MemberCarriers?.Preserve(_previous, _desired);
            await _store
                ._devices
                .AssignEnterpriseEndpointsAsync(
                    _store._context,
                    _scope,
                    _current.Row,
                    _desired,
                    _previous,
                    _patchResult,
                    cancellationToken)
                .ConfigureAwait(false);

            _existingBle = _previous[ScimDeviceCredentialStore.BluetoothSchema] is JsonObject;
            if (_existingBle)
            {
                ScimBleAddressDefault.Supply(_type, _desired);
            }

            var members = await ScimMemberCompletion
                .ResolveAsync(_store._context, _scope, _type, _current.Row, [_previous, _desired], cancellationToken)
                .ConfigureAwait(false);

            if (members is not null)
            {
                members.Supply(_desired);
                KeepEqualMembers(members);
            }

            _fields = JsonSerializer.SerializeToElement(_desired);
            var previous = JsonSerializer.SerializeToElement(_previous);

            // WHY: A grant per type value selects the elements by their type, so the element check needs the
            // derived member type; only the field check judges the revisions without the derived values.
            ScimChannelElements.Authorize(_scope, _type, previous, _fields, _evaluator);
            ScimFieldWriteAuthorization.ValidateFieldChanges(
                _scope,
                _type,
                members?.WithoutDerivedValues(_previous) ?? previous,
                members?.WithoutDerivedValues(_desired) ?? _fields,
                _patchResult,
                _evaluator);

            await RankAsync(previous, cancellationToken)
                .ConfigureAwait(false);

            if (_replacement is null)
            {
                ExtendPublication(_restored.Operations(_type, _desired));
            }
        }

        /// <summary>
        ///     Keeps the stored members the caller cannot write when the completed members equal them.
        /// </summary>
        /// <remarks>
        ///     WHY: A client may send a member by its value alone, so the members equal the stored ones only after
        ///     their type and reference are derived.
        /// </remarks>
        private void KeepEqualMembers(
            ScimMemberCompletion members
        )
        {
            ScimChannelElements.KeepEqual(_scope, _type, _previous, _desired, _evaluator, _restored);
            if (_type.BaseSchema.TryGetAttribute(ScimAttributeNames.Members, out var field)
                && !_scope.CanWriteField(_type.BaseSchema.Id, field.Name)
                && _previous[field.Name] is { } stored
                && ScimValueEquality.Equal(
                    field,
                    members
                        .WithoutDerivedValues(_previous)
                        .MemberOrDefault(field.Name),
                    members
                        .WithoutDerivedValues(_desired)
                        .MemberOrDefault(field.Name),
                    _evaluator))
            {
                _restored.Add(_type.BaseSchema.Id, field, stored, _desired[field.Name]);
                _desired[field.Name] = stored.DeepClone();
            }
        }

        /// <summary>
        ///     Puts back the stored values the channel leaves alone, over any rule for omitted attributes, and drops
        ///     the references its new identifiers make stale.
        /// </summary>
        private void KeepValues()
        {
            if (_scope.KeptValues is not { } kept)
            {
                return;
            }

            var operations = new JsonArray();
            kept.DropStaleReferences(_type, _previous, _desired, operations);
            var restored = kept.Restore(_type, _previous, _desired, operations);
            if (_replacement is null
                && operations.Count > 0)
            {
                ExtendPublication(operations);
            }

            _session.AppliedPutRules.RemoveAll(rule => restored.Any(path => rule == path
                || rule.StartsWith(path + ".", StringComparison.Ordinal)));
        }

        /// <summary>
        ///     Assigns or validates the server-generated values, supplies a new default Bluetooth address and
        ///     validates the Entra profile.
        /// </summary>
        public async Task AssignServerValuesAsync(
            CancellationToken cancellationToken
        )
        {
            // WHY: Protection checks read the requested representation; fields is replaced by the server-assigned
            // one only after the last check.
            var protection = new ProtectedPaths(
                _scope,
                _type,
                _current.Snapshot.Resource,
                _fields,
                _changes,
                _storedPrivate,
                _assigned,
                _patchResult);

            _generation = _store.Generators(_scope, _type, _id, _fields);
            var newOwnerPaths = _generation is null
                ? null
                : ScimResourceInputValidator.NewServerValuePaths(
                    _type,
                    _current.Snapshot.Resource,
                    _fields,
                    _patchResult,
                    _evaluator);

            if (newOwnerPaths is { Count: > 0 }
                || ScimResourceInputValidator.NeedsServerValues(_type, _fields, protection.Contains))
            {
                (_fields, _generatedPrivate, var generated) = await AssignReadOnlyAttributesAsync(
                        _type,
                        _fields,
                        protection.Contains,
                        _evaluator,
                        _generation,
                        true,
                        newOwnerPaths,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (generated)
                {
                    _desired = ScimJsonValues.Required<JsonObject>(_fields);
                }
            }
            else
            {
                ScimResourceInputValidator.ValidateServerValues(_type, _fields, protection.Contains, _evaluator);
            }

            if (!_existingBle
                && ScimBleAddressDefault.Supply(_type, _desired))
            {
                _fields = JsonSerializer.SerializeToElement(_desired);
            }

            await ValidateIdentityRulesAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>Validates the manager reference and the Entra profile of the requested fields.</summary>
        private async Task ValidateIdentityRulesAsync(
            CancellationToken cancellationToken
        )
        {
            ScimResourceInputValidator.ValidateManagerIdentity(_fields, _evaluator);
            await ScimEntraRules
                .ValidateAsync(
                    _store._context,
                    _store._entraAuthority,
                    _scope,
                    _current.Row,
                    _fields,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>
        ///     Stages the credential, device, private and returned protected values and names their paths.
        /// </summary>
        /// <param name="preparedCredential">The password change derived before this transaction, if any.</param>
        /// <param name="cancellationToken">Cancels the staging.</param>
        public async Task<IReadOnlyList<string>> StageProtectedAsync(
            ScimPreparedCredentialChange? preparedCredential,
            CancellationToken cancellationToken
        )
        {
            var device = _type.BaseSchema.Id == ScimDeviceSchemas.Device.Id;
            _credential = device
                ? null
                : await _store
                    ._credentials
                    .ConfirmAsync(_scope, _type, _credentials, _fields, preparedCredential, cancellationToken)
                    .ConfigureAwait(false);

            if (_credential is not null)
            {
                ScimCredentialProcessor.RequireWriteGrant(_scope, _type);
            }

            var deviceChanges = device
                ? await _store
                    ._devices
                    .StageAsync(
                        _store._context,
                        _scope,
                        _type,
                        _current.Row,
                        _fields,
                        _credentials,
                        _session,
                        cancellationToken)
                    .ConfigureAwait(false)
                : PasswordChange(
                    _credential is not null
                    && (_credential.Verifier is not null || _user?.PasswordVerifier is not null));

            var privateChanges = await StagePrivateAsync(cancellationToken)
                .ConfigureAwait(false);

            var returnedChanges = await _store
                ._devices
                .StageReturnedAsync(
                    _store._context,
                    _scope,
                    _type,
                    _current.Row,
                    _desired,
                    _previous,
                    _session,
                    cancellationToken)
                .ConfigureAwait(false);

            return [.. deviceChanges, .. privateChanges, .. returnedChanges];
        }

        /// <summary>
        ///     Returns the unchanged caller representation when nothing changed, otherwise writes the identity and
        ///     attributes and journals the update.
        /// </summary>
        public async Task<ScimResourceSnapshot> FinishAsync(
            IReadOnlyList<string> protectedChanges,
            CancellationToken cancellationToken
        )
        {
            // WHY: A carrier of a mirrored member that moved changes the client's representation, so it advances
            // the revision like any other change, even when the stored attributes stay the same.
            var carriersChanged = await _store
                .StageCarriersAsync(_scope, _session, _current.Row.StorageKey, _desired, false, cancellationToken)
                .ConfigureAwait(false);

            if (protectedChanges.Count == 0
                && !carriersChanged
                && JsonNode.DeepEquals(_previous, _desired))
            {
                // WHY: A resent value changes no field but moves its origin to a higher or equal rank.
                StageResentOrigins();
                _scope.TransactionEvidence?.ObserveChange(false);

                return await _store
                    .ProjectCallerAsync(
                        _scope,
                        _type,
                        _current.Snapshot,
                        _session.AsyncExecution is not null,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            _scope.TransactionEvidence?.ObserveChange(true);
            var identity = _store.StageUpdatedIdentity(
                _scope,
                _type,
                _current,
                _user,
                _fields,
                _credential,
                _session);

            await ScimAttributeRepository
                .StageReplaceAsync(
                    _store._context,
                    identity,
                    _type,
                    _session,
                    _scope.ServiceBase,
                    _scope.EffectiveReferenceTypes,
                    ScimDeviceCredentialStore.OrdinaryBody(_type, _fields),
                    cancellationToken)
                .ConfigureAwait(false);

            await StageChannelsAsync(identity, protectedChanges, carriersChanged, cancellationToken)
                .ConfigureAwait(false);

            return await JournalAsync(identity, protectedChanges, cancellationToken)
                .ConfigureAwait(false);
        }

        private async Task<ScimResourceSnapshot?> GuardAsync(
            ScimWriteGuard guard,
            CancellationToken cancellationToken
        )
        {
            var visible = await _store
                .ProjectCallerAsync(_scope, _type, _current.Snapshot, false, cancellationToken)
                .ConfigureAwait(false);

            try
            {
                guard(visible);

                return null;
            }
            catch (ScimProtocolException error) when (error.Status == ScimHttpStatusCodes.PreconditionFailed
                && _scope.WriteConfirmation is { Eligible: true } confirmation)
            {
                var journal = await _store
                    ._context
                    .Set<ScimJournalEntry>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        entry => entry.StorageKey == _current.Row.StorageKey && entry.Revision == _current.Row.Revision,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!ConfirmsRepeatedWrite(
                    journal,
                    confirmation,
                    _scope,
                    _type,
                    _id,
                    _operation,
                    _current.Row,
                    visible))
                {
                    throw;
                }

                return _session.AsyncExecution is null
                    ? visible
                    : await _store
                        .ProjectCallerAsync(_scope, _type, _current.Snapshot, true, cancellationToken)
                        .ConfigureAwait(false);
            }
        }

        private Task<List<string>> StagePrivateAsync(
            CancellationToken cancellationToken
        ) => _store._private.StageAsync(
            _store._context,
            _scope,
            _type,
            _current.Row,
            _storedPrivate,
            _customInputs,
            _current.Snapshot.Resource,
            _fields,
            _patchResult,
            _session,
            _generatedPrivate,
            _generation is null
                ? null
                : _generation.GeneralAsync,
            _generation is null
                ? null
                : _generation.PrivateAsync,
            _generation?.WasInvoked == true,
            cancellationToken);

        /// <summary>
        ///     Projects the updated resource for its caller and journals the change with its write proof.
        /// </summary>
        private async Task<ScimResourceSnapshot> JournalAsync(
            ScimResourceRecord identity,
            IReadOnlyList<string> protectedChanges,
            CancellationToken cancellationToken
        )
        {
            var result = Snapshot(_desired, identity);
            var callerResult = await _store
                .ProjectCallerAsync(
                    _scope,
                    _type,
                    result,
                    _session.AsyncExecution is not null && _scope.WriteConfirmation is null,
                    cancellationToken)
                .ConfigureAwait(false);

            await _store
                .RecordChangeAsync(
                    _scope,
                    _type,
                    identity,
                    _current.Snapshot,
                    result,
                    _operation,
                    _session,
                    protectedChanges,
                    _publicationPatch,
                    _scope.WriteConfirmation?.Seal(_session.OperationId, callerResult),
                    _membershipTargets,
                    _readers,
                    cancellationToken)
                .ConfigureAwait(false);

            return _session.AsyncExecution is not null && _scope.WriteConfirmation is not null
                ? await _store
                    .ProjectCallerAsync(_scope, _type, result, true, cancellationToken)
                    .ConfigureAwait(false)
                : callerResult;
        }
    }
}
